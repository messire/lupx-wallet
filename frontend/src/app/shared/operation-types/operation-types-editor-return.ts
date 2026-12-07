import { Injectable, inject } from '@angular/core';
import { ParamMap, Params, Router } from '@angular/router';
import { FormDraftService } from '../forms/form-draft';
import { OPERATION_TYPES_EDITOR_PATH, OperationTypesEditorKind, operationTypesEditorQuery } from './operation-types-editor-link';

/** Query parameter of a return URL that asks the page to reopen the form of the saved draft (`draft=<key>`). */
export const FORM_DRAFT_QUERY_PARAM = 'draft';

/**
 * «Открыть справочник» from the type selector of any form (issue #65 §1, §6) — one mechanism for every entry point
 * (operation create/edit, plan create/edit, fund spending, loan payment):
 *
 * - `open` saves the form value under the form's key and opens the reference editor; the editor's «Вернуться к
 *   операции» goes to the current page with `reopen` merged into its query and `draft=<key>`;
 * - the page sees `isRequested(params, key)`, reopens the same form (create, or edit of the same entity from
 *   `reopen`/the draft), and the form restores the value with `take(key)` — once.
 */
@Injectable({ providedIn: 'root' })
export class OperationTypesEditorReturn {
  private readonly drafts = inject(FormDraftService);
  private readonly router = inject(Router);

  /** Saves the draft and navigates to the editor; returns the URL that reopens the form. */
  open<T>(key: string, value: T, options: { kind: OperationTypesEditorKind; typeId?: string | null; reopen?: Params }): string {
    const returnUrl = this.returnUrl(key, options.reopen ?? {});
    this.drafts.save(key, value, returnUrl);
    void this.router.navigate([OPERATION_TYPES_EDITOR_PATH], {
      queryParams: operationTypesEditorQuery({ kind: options.kind, typeId: options.typeId ?? null, returnTo: returnUrl }),
    });
    return returnUrl;
  }

  /** The current page with `reopen` merged into its query and `draft=<key>`. */
  returnUrl(key: string, reopen: Params = {}): string {
    const tree = this.router.createUrlTree([], { queryParams: { ...reopen, [FORM_DRAFT_QUERY_PARAM]: key }, queryParamsHandling: 'merge' });
    return this.router.serializeUrl(tree);
  }

  /** The URL asks to reopen the form of `key`. */
  isRequested(params: ParamMap, key: string): boolean {
    return params.get(FORM_DRAFT_QUERY_PARAM) === key;
  }

  /** The saved value without removing it (the page decides which form to reopen). */
  peek<T>(key: string): T | null {
    return this.drafts.peek<T>(key)?.value ?? null;
  }

  /** The saved value, removed — a draft is restored once. */
  take<T>(key: string): T | null {
    return this.drafts.take<T>(key)?.value ?? null;
  }
}
