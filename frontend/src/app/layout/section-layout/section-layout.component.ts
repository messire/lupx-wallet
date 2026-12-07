import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, IsActiveMatchOptions, Params, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { combineLatest, map, of, switchMap } from 'rxjs';
import { ProdCopyApiService } from '../../data-access/maintenance/prod-copy-api.service';

/** One tab of a navigation section (route `data.tabs`). */
export interface SectionTab {
  /** Path relative to the section route, '' for the section's default view. */
  path: string;
  label: string;
  /** Shown only when the feature is available: `prodCopy` — only on the staging stand (ADR-0016). */
  requires?: 'prodCopy';
}

/**
 * Route-level wrapper of a navigation section (docs/design/v2/01-product-and-navigation.md
 * "Новая структура"): renders the section's tabs as links (so every tab is a real URL with
 * back/forward and reload) and the active tab's page below. Pages stay in their own features;
 * this component knows only the tab list from route data.
 */
@Component({
  selector: 'app-section-layout',
  standalone: true,
  imports: [RouterLink, RouterLinkActive, RouterOutlet],
  template: `
    @if (tabs().length > 1) {
      <nav class="section-tabs" [attr.aria-label]="label()">
        <div class="section-tabs__list">
          @for (tab of tabs(); track tab.path) {
            <a
              class="section-tabs__tab"
              [routerLink]="tab.path ? tab.path : './'"
              [queryParams]="sharedQuery()"
              routerLinkActive="is-active"
              [routerLinkActiveOptions]="tab.path ? subsetMatch : exactPathMatch"
              ariaCurrentWhenActive="page"
              >{{ tab.label }}</a
            >
          }
        </div>
      </nav>
    }
    <router-outlet />
  `,
  styleUrl: './section-layout.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SectionLayoutComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly prodCopy = inject(ProdCopyApiService);

  /**
   * Query params, matrix params and fragment never decide the active tab: pages keep their
   * applied filters / deep links in the query (`/operations?walletId=…`, `/planning?planId=…`),
   * and `{ exact: true }` would also require an exact query match (no tab would be active).
   */
  readonly exactPathMatch: IsActiveMatchOptions = {
    paths: 'exact',
    queryParams: 'ignored',
    matrixParams: 'ignored',
    fragment: 'ignored',
  };

  readonly subsetMatch: IsActiveMatchOptions = {
    paths: 'subset',
    queryParams: 'ignored',
    matrixParams: 'ignored',
    fragment: 'ignored',
  };

  readonly tabs = toSignal(
    this.route.data.pipe(
      map((data) => (data['tabs'] as SectionTab[] | undefined) ?? []),
      switchMap((tabs) =>
        tabs.some((tab) => tab.requires === 'prodCopy')
          ? combineLatest([of(tabs), this.prodCopy.isAvailable()]).pipe(
              map(([all, available]) => all.filter((tab) => tab.requires !== 'prodCopy' || available)),
            )
          : of(tabs),
      ),
    ),
    { initialValue: [] as SectionTab[] },
  );

  /**
   * Query params common to every tab of the section (route `data.sharedQueryParams`, e.g. the period, currency and
   * scope of «Планирование», ADR-0017 §11): tab links carry the current values over; other params (deep links such as
   * `planId`) stay on their tab.
   */
  readonly sharedQuery = toSignal(
    combineLatest([this.route.data, this.route.queryParamMap]).pipe(
      map(([data, query]) => {
        const params: Params = {};
        for (const key of (data['sharedQueryParams'] as string[] | undefined) ?? []) {
          const values = query.getAll(key);
          if (values.length > 0) {
            params[key] = values.length > 1 ? values : values[0];
          }
        }
        return params;
      }),
    ),
    { initialValue: {} as Params },
  );

  readonly label = toSignal(this.route.data.pipe(map((data) => `Вкладки раздела «${data['title'] ?? ''}»`)), {
    initialValue: '',
  });
}
