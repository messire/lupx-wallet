import {
  ChangeDetectionStrategy,
  Component,
  ComponentRef,
  DestroyRef,
  EmbeddedViewRef,
  Injector,
  OutputEmitterRef,
  OutputRefSubscription,
  TemplateRef,
  Type,
  ViewContainerRef,
  afterNextRender,
  effect,
  inject,
  input,
  output,
  untracked,
} from '@angular/core';
import { RendererLoader, ThemeRenderer } from './theme-definition';
import { SlotId } from './theme-slots';
import { ThemeService } from './theme.service';
import { keepTopLayerAcrossMove } from './top-layer';

/**
 * How long a content slot waits for a not yet imported theme renderer before it shows the default one (first paint
 * only). The theme's renderers are preloaded when it is applied, so this is a safety net for a slow network.
 */
export const FIRST_PAINT_WAIT_MS = 1500;

/**
 * A themable block (ADR-0015 §4): renders the active theme's renderer for `name`, or `fallback` (the default
 * renderer = the Indigo Glass markup) when the theme has none.
 *
 * ```html
 * <lw-theme-slot name="wallets.list" [fallback]="walletsListRenderer" [vm]="walletsListVm()" (action)="onWalletsListAction($event)" />
 * ```
 *
 * - The renderer is created with `ViewContainerRef.createComponent` next to this element (the host is
 *   `display: contents`, so it adds no box). It gets `vm` through `setInput('vm', …)` on every change and its
 *   `action` output is re-emitted here.
 * - A theme switch swaps only the renderer: the page that owns the slot, its signals, forms, open dialogs and the
 *   URL stay as they are; no request is repeated. The switch follows `ThemeService.appliedTheme` (after the theme CSS
 *   is in place). A lazy renderer that fails to load leaves the default one and logs an error.
 * - Lazy renderers are cached (and preloaded on theme apply) by `ThemeService`: an already imported one is created at
 *   once, synchronously. On first paint a content slot whose theme renderer is still loading renders nothing until it
 *   arrives (never the default renderer first — no layout shift, no double mount animations); only after
 *   {@link FIRST_PAINT_WAIT_MS} it shows the default renderer meanwhile. On a later theme switch the previous renderer
 *   stays until the new one is loaded.
 * - `content` (shell only): a template rendered once and projected into the renderer's `<ng-content>`; its DOM nodes
 *   move from renderer to renderer, so e.g. the routed page under it survives a layout change. On first render a slot
 *   with `content` waits for the theme's layout instead of showing the default one first, so the page is created
 *   inside its final layout (a dialog opened by a deep link is never moved). On a later swap the move keeps modal
 *   dialogs modal, open popovers open and focus where it was ({@link keepTopLayerAcrossMove}).
 */
@Component({
  selector: 'lw-theme-slot',
  standalone: true,
  template: '',
  host: { style: 'display: contents' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ThemeSlotComponent<TVm = unknown, TIntent = unknown> {
  private readonly themeService = inject(ThemeService);
  private readonly container = inject(ViewContainerRef);
  private readonly injector = inject(Injector);

  readonly name = input.required<SlotId>();
  readonly vm = input.required<TVm>();
  /**
   * Default renderer of the slot (the current Indigo Glass markup), owned by the page/feature. Its `vm`/`action`
   * types are the slot contract: the template type checker infers `TVm`/`TIntent` of this slot from it.
   */
  readonly fallback = input.required<Type<ThemeRenderer<TVm, TIntent>>>();
  /** Shell only: content projected into the renderer (rendered once, kept across renderer swaps). */
  readonly content = input<TemplateRef<unknown> | null>(null);
  readonly action = output<TIntent>();

  private rendered: { type: Type<unknown>; ref: ComponentRef<unknown>; subscription: OutputRefSubscription | null } | null = null;
  private contentView: EmbeddedViewRef<unknown> | null = null;
  private request = 0;
  private readonly pendingTimers = new Set<ReturnType<typeof setTimeout>>();
  /** Loads this slot still waits for (released on destroy, so `data-theme-ready` never sticks). */
  private readonly pendingDone = new Set<() => void>();

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.request++;
      this.pendingDone.forEach((done) => done());
      this.pendingDone.clear();
      this.pendingTimers.forEach((timer) => clearTimeout(timer));
      this.pendingTimers.clear();
    });

    effect(() => {
      const slot = this.name();
      const fallback = this.fallback();
      const definition = this.themeService.appliedDefinition();
      const loader: RendererLoader | undefined = slot === 'shell.layout' ? definition.shellLayout : definition.renderers[slot];
      const request = ++this.request;
      untracked(() => {
        if (!loader) {
          this.render(fallback);
          return;
        }
        const loaded = this.themeService.loadedRenderer(loader);
        if (loaded) {
          this.render(loaded);
          return;
        }
        if (!this.rendered && !this.content()) {
          // First paint of a content slot: wait for the theme renderer (usually preloaded by ThemeService already),
          // never flash the default one first; only a slow import shows the default one meanwhile.
          const timer = setTimeout(() => {
            if (request === this.request && !this.rendered) {
              this.render(fallback);
            }
          }, FIRST_PAINT_WAIT_MS);
          this.pendingTimers.add(timer);
        }
        const done = this.themeService.trackSlotLoad();
        this.pendingDone.add(done);
        const settle = (rendered: boolean) => {
          const finish = () => {
            this.pendingDone.delete(done);
            done();
          };
          if (rendered) {
            afterNextRender({ read: finish }, { injector: this.injector });
          } else {
            finish();
          }
        };
        this.themeService.loadRenderer(loader).then(
          (type) => {
            const current = request === this.request;
            if (current) {
              this.render(type);
            }
            settle(current);
          },
          (error: unknown) => {
            const current = request === this.request;
            if (current) {
              console.error(`Renderer of slot "${slot}" for theme "${definition.id}" failed to load; using the default one.`, error);
              this.render(fallback);
            }
            settle(current);
          },
        );
      });
    });

    effect(() => {
      const vm = this.vm();
      untracked(() => this.rendered?.ref.setInput('vm', vm));
    });
  }

  private render(type: Type<unknown>): void {
    if (this.rendered?.type === type) {
      return;
    }
    const previous = this.rendered;
    const projectableNodes = this.projectableNodes();
    let ref!: ComponentRef<unknown>;
    let subscription: OutputRefSubscription | null = null;
    const create = () => {
      // Always appended after the existing views (the content view, the previous renderer): inserting before a view
      // whose nodes were moved into a renderer would target a node that is no longer a child of this container.
      ref = this.container.createComponent(type, { index: this.container.length, projectableNodes });
      ref.setInput('vm', untracked(() => this.vm()));
      const emitter = (ref.instance as { action?: OutputEmitterRef<TIntent> }).action;
      subscription = emitter && typeof emitter.subscribe === 'function' ? emitter.subscribe((intent) => this.action.emit(intent)) : null;
      if (previous) {
        previous.subscription?.unsubscribe();
        previous.ref.destroy();
      }
    };
    if (previous && projectableNodes) {
      // The page area moves from the previous layout into the new one.
      keepTopLayerAcrossMove(projectableNodes[0], create);
    } else {
      create();
    }
    this.rendered = { type, ref, subscription };
    ref.changeDetectorRef.markForCheck();
  }

  private projectableNodes(): Node[][] | undefined {
    const template = untracked(() => this.content());
    if (!template) {
      return undefined;
    }
    this.contentView ??= this.container.createEmbeddedView(template, null, { index: 0 });
    return [this.contentView.rootNodes as Node[]];
  }
}
