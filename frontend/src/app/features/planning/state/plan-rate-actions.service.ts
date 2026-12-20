import { Injectable, inject, signal } from '@angular/core';
import { extractErrorMessage } from '../../../core/http/problem-details';
import { ExchangeRatesApiService } from '../../../data-access/exchange-rates/exchange-rates-api.service';
import { PLAN_ISSUE_ACTIONS, PlanIssue, PlanIssueRate, PlanIssueState, ratePairText } from '../view-models/plan-issues.view-model';

/**
 * Commands of the plan issues about rates (#142, ADR-0031), shared by the «Обзор» and the saved plan cabinet:
 * «Обновить курсы» — POST /exchange-rates/refresh, then the owner's recalculation with its own params (period, currency,
 * wallets stay); «Указать вручную» — PUT /exchange-rates/manual for exactly the pair and date of the issue, then the
 * recalculation. An attempt that did not remove the reason leaves its outcome at the issue: the explanation and the
 * actions stay, a fixed reason simply disappears with the next answer. Provided by the page.
 */
@Injectable()
export class PlanRateActions {
  private readonly rates = inject(ExchangeRatesApiService);

  private readonly running = signal<string | null>(null);
  /** The issue whose command asked for the recalculation in flight. */
  private readonly lastKey = signal<string | null>(null);
  private readonly feedback = signal<Readonly<Record<string, string>>>({});

  /** The issue «Указать вручную» is open for. */
  readonly dialog = signal<{ issueKey: string; rate: PlanIssueRate } | null>(null);
  readonly dialogError = signal<string | null>(null);
  readonly saving = signal(false);

  /**
   * State of the issues for the view model. While the recalculation runs the issue stays busy and no outcome is shown:
   * «курса по-прежнему нет» is said only about the new answer.
   */
  state(recalculating: boolean): PlanIssueState {
    return {
      busyKey: this.running() ?? (recalculating ? this.lastKey() : null),
      feedback: recalculating || this.running() ? {} : this.feedback(),
    };
  }

  /** Runs a command of an issue; `recalculate` reloads the owner's read model with its current params. */
  handle(issue: PlanIssue | undefined, actionId: string, recalculate: () => void): void {
    if (!issue || this.running()) {
      return;
    }
    if (actionId === PLAN_ISSUE_ACTIONS.refreshRates) {
      this.refresh(issue, recalculate);
    } else if (actionId === PLAN_ISSUE_ACTIONS.enterRate && issue.rate) {
      this.dialogError.set(null);
      this.dialog.set({ issueKey: issue.key, rate: issue.rate });
    }
  }

  closeDialog(): void {
    if (!this.saving()) {
      this.dialog.set(null);
      this.dialogError.set(null);
    }
  }

  /** Saves the entered rate of the open dialog and recalculates. */
  save(rate: string, recalculate: () => void): void {
    const target = this.dialog();
    if (!target || this.saving()) {
      return;
    }
    this.saving.set(true);
    this.dialogError.set(null);
    this.rates
      .setManual({ fromCurrencyId: target.rate.fromCurrencyId, toCurrencyId: target.rate.toCurrencyId, rate, date: target.rate.date })
      .subscribe({
        next: () => {
          this.saving.set(false);
          this.dialog.set(null);
          this.settle(target.issueKey, 'Курс сохранён, суммы по-прежнему не учтены');
          recalculate();
        },
        error: (error: unknown) => {
          this.saving.set(false);
          this.dialogError.set(extractErrorMessage(error, 'Не удалось сохранить курс.'));
        },
      });
  }

  private refresh(issue: PlanIssue, recalculate: () => void): void {
    this.running.set(issue.key);
    this.rates.refresh().subscribe({
      next: () => {
        this.running.set(null);
        this.settle(issue.key, issue.rate ? `Курсы обновлены, курса ${ratePairText(issue.rate)} в источнике нет` : 'Курсы обновлены, причина осталась');
        recalculate();
      },
      error: (error: unknown) => {
        this.running.set(null);
        this.feedback.update((all) => ({ ...all, [issue.key]: extractErrorMessage(error, 'Не удалось обновить курсы.') }));
      },
    });
  }

  /** Remembers what to say if the issue is still there after the recalculation. */
  private settle(issueKey: string, message: string): void {
    this.lastKey.set(issueKey);
    this.feedback.update((all) => ({ ...all, [issueKey]: message }));
  }
}
