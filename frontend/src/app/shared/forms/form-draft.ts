import { Injectable } from '@angular/core';

/** sessionStorage key prefix of saved form drafts (issue #65 §6: return from the reference editor to the draft). */
export const FORM_DRAFT_KEY_PREFIX = 'lw.draft.v1.';

/** A saved draft: the form value and the URL that reopens the form. */
export interface FormDraft<T> {
  readonly value: T;
  readonly returnUrl: string;
}

/**
 * Drafts of forms left for another screen (the operation form → «Открыть справочник»). Kept in sessionStorage — one
 * tab, survives a reload, gone with the tab; an unavailable storage keeps the draft in memory for the session.
 * `take` reads and removes, so a draft is restored once.
 */
@Injectable({ providedIn: 'root' })
export class FormDraftService {
  private readonly memory = new Map<string, string>();

  save<T>(key: string, value: T, returnUrl: string): void {
    const raw = JSON.stringify({ value, returnUrl } satisfies FormDraft<T>);
    try {
      sessionStorage.setItem(FORM_DRAFT_KEY_PREFIX + key, raw);
    } catch {
      this.memory.set(key, raw);
    }
  }

  peek<T>(key: string): FormDraft<T> | null {
    let raw: string | null = null;
    try {
      raw = sessionStorage.getItem(FORM_DRAFT_KEY_PREFIX + key);
    } catch {
      raw = null;
    }
    raw ??= this.memory.get(key) ?? null;
    if (!raw) {
      return null;
    }
    try {
      const parsed = JSON.parse(raw) as FormDraft<T>;
      return parsed && typeof parsed.returnUrl === 'string' ? parsed : null;
    } catch {
      return null;
    }
  }

  take<T>(key: string): FormDraft<T> | null {
    const draft = this.peek<T>(key);
    this.clear(key);
    return draft;
  }

  clear(key: string): void {
    this.memory.delete(key);
    try {
      sessionStorage.removeItem(FORM_DRAFT_KEY_PREFIX + key);
    } catch {
      // Nothing stored.
    }
  }
}
