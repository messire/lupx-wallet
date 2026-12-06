import {
  ChangeDetectionStrategy,
  Component,
  ComponentRef,
  EmbeddedViewRef,
  OutputEmitterRef,
  OutputRefSubscription,
  TemplateRef,
  Type,
  ViewContainerRef,
  effect,
  inject,
  input,
  output,
  untracked,
} from '@angular/core';
import { RendererLoader, ThemeRenderer } from './theme-definition';
import { SlotId } from './theme-slots';
import { ThemeService } from './theme.service';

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
 * - `content` (shell only): a template rendered once and projected into the renderer's `<ng-content>`; its DOM nodes
 *   move from renderer to renderer, so e.g. the routed page under it survives a layout change.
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

  constructor() {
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
        if (!this.rendered) {
          // First paint while the theme renderer loads: the default one, so the block is never empty.
          this.render(fallback);
        }
        loader().then(
          (type) => request === this.request && this.render(type),
          (error: unknown) => {
            if (request === this.request) {
              console.error(`Renderer of slot "${slot}" for theme "${definition.id}" failed to load; using the default one.`, error);
              this.render(fallback);
            }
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
    const projectableNodes = this.projectableNodes();
    // Always appended after the existing views (the content view, the previous renderer): inserting before a view
    // whose nodes were moved into a renderer would target a node that is no longer a child of this container.
    const ref = this.container.createComponent(type, { index: this.container.length, projectableNodes });
    ref.setInput('vm', untracked(() => this.vm()));
    const emitter = (ref.instance as { action?: OutputEmitterRef<TIntent> }).action;
    const subscription = emitter && typeof emitter.subscribe === 'function' ? emitter.subscribe((intent) => this.action.emit(intent)) : null;

    const previous = this.rendered;
    this.rendered = { type, ref, subscription };
    if (previous) {
      previous.subscription?.unsubscribe();
      previous.ref.destroy();
    }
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
