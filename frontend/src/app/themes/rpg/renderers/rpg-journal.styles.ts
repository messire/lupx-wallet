/**
 * Styles shared by the vellum journals of the RPG theme (`operations.journal`, `transfers.list`): a parchment page
 * with a binding and a red margin line, ink rows with dashed rules, cards on phones.
 */
export const RPG_JOURNAL_STYLES = `
  :host {
    display: block;
  }
  .jpage {
    --rpg-vellum-pad: 12px 20px 12px 34px;
  }
  .jpage__hd {
    display: flex;
    flex-wrap: wrap;
    align-items: baseline;
    justify-content: space-between;
    gap: 4px 10px;
    padding-bottom: 8px;
    border-bottom: 1.5px solid var(--rpg-ink-line);
  }
  .jpage__hd h2 {
    margin: 0;
    font: 700 16px var(--rpg-font-display);
    letter-spacing: 0.04em;
    color: var(--rpg-ink);
  }
  .jpage__hd small {
    font: 500 12.5px var(--rpg-font-display);
    letter-spacing: 0.06em;
    color: var(--rpg-ink-2);
  }
  .scroll {
    overflow-x: auto;
  }
  .scroll:focus-visible {
    outline: 2px solid var(--rpg-ink-blue);
    outline-offset: 2px;
  }
  table {
    width: 100%;
    border-collapse: collapse;
    color: var(--rpg-ink);
  }
  th {
    padding: 7px 8px 5px;
    text-align: left;
    font: 500 12px var(--rpg-font-display);
    letter-spacing: 0.06em;
    color: var(--rpg-ink-2);
    border-bottom: 1px solid rgba(91, 71, 49, 0.35);
    white-space: nowrap;
  }
  td {
    padding: 8px;
    vertical-align: middle;
    border-bottom: 1px dashed rgba(91, 71, 49, 0.35);
  }
  tr:last-child td {
    border-bottom: 0;
  }
  tbody tr:hover td {
    background: rgba(255, 255, 255, 0.18);
  }
  .date-col {
    width: 1%;
    white-space: nowrap;
    color: var(--rpg-ink-red);
    font-weight: 700;
    font-size: 14px;
  }
  .date-col small {
    display: block;
    font-weight: 500;
    font-size: 11.5px;
    color: var(--rpg-ink-2);
  }
  .ico-col {
    width: 1%;
    padding-inline: 2px;
  }
  .op-ico {
    display: grid;
    place-items: center;
    width: 30px;
    height: 30px;
    border-radius: 50%;
    color: var(--rpg-ink-red);
    box-shadow: inset 0 0 0 1.4px currentColor;
  }
  .op-ico--income {
    color: var(--rpg-ink-green);
  }
  .op-ico--neutral {
    color: var(--rpg-ink-2);
  }
  .op-ico--transfer {
    color: var(--rpg-ink-blue);
  }
  .main-col b {
    display: block;
    font-weight: 700;
    font-size: 14.5px;
  }
  /* Issue #130: the description — a second line under the category, at most two lines (full text in title). */
  .row-description {
    display: -webkit-box;
    -webkit-box-orient: vertical;
    -webkit-line-clamp: 2;
    overflow: hidden;
    overflow-wrap: anywhere;
    margin-top: 2px;
    max-width: 42ch;
    font-size: 12.5px;
    color: var(--rpg-ink-2);
  }

  .row-note,
  .main-col small,
  .amount-col small {
    display: block;
    font-size: 12.5px;
    color: var(--rpg-ink-2);
  }
  .wallet-col {
    font-size: 14px;
    color: var(--rpg-ink-2);
  }
  .amount-col {
    text-align: right;
    white-space: nowrap;
  }
  .amount {
    font-weight: 700;
    font-size: 15.5px;
    color: var(--rpg-ink);
  }
  .amount--income {
    color: var(--rpg-ink-green);
  }
  .amount--expense {
    color: var(--rpg-ink-red);
  }
  .amount--transfer {
    color: var(--rpg-ink-blue);
  }
  .status-col {
    width: 1%;
    white-space: nowrap;
  }
  .stamp {
    display: inline-block;
    padding: 2px 6px;
    border-radius: 3px;
    font: 700 11px/1.2 var(--rpg-font-display);
    letter-spacing: 0.06em;
    transform: rotate(-3deg);
    color: var(--rpg-ink-2);
    box-shadow: inset 0 0 0 1.5px currentColor;
  }
  .stamp--del {
    color: var(--rpg-ink-red);
  }
  td.actions {
    width: 1%;
    text-align: right;
    white-space: nowrap;
  }
  .history-link {
    margin-right: 6px;
    font-size: 13px;
    font-weight: 700;
    color: var(--rpg-ink-blue);
    text-decoration: underline;
    text-underline-offset: 2px;
  }
  .row-btn {
    display: inline-grid;
    place-items: center;
    width: 36px;
    height: 36px;
    vertical-align: middle;
    border: 0;
    border-radius: 5px;
    color: var(--rpg-ink-2);
    background: transparent;
    box-shadow: inset 0 0 0 1px rgba(138, 115, 80, 0.6);
    cursor: pointer;
  }
  .row-btn:hover {
    color: var(--rpg-ink);
    background: rgba(255, 255, 255, 0.4);
  }
  .row-btn:focus-visible,
  .history-link:focus-visible {
    outline: 2px solid var(--rpg-ink-blue);
    outline-offset: 2px;
  }
  tr.is-deleted .main-col b,
  tr.is-deleted .amount {
    text-decoration: line-through;
    text-decoration-thickness: 1.5px;
  }
  tr.is-deleted td {
    background: repeating-linear-gradient(135deg, rgba(154, 42, 29, 0.05) 0 8px, transparent 8px 16px);
  }
  tr.is-flashing td {
    background: rgba(244, 213, 142, 0.45);
  }
  .foot {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding-top: 10px;
    border-top: 1.5px solid var(--rpg-ink-line);
    font-size: 13.5px;
    color: var(--rpg-ink-2);
  }
  .state {
    padding: 6px 0;
  }
  @media (max-width: 899px) {
    .jpage {
      --rpg-vellum-pad: 10px 12px 10px 26px;
      --rpg-margin-x: 16px;
    }
    thead {
      position: absolute;
      width: 1px;
      height: 1px;
      overflow: hidden;
      clip-path: inset(50%);
    }
    table,
    tbody {
      display: block;
    }
    tbody tr {
      display: grid;
      grid-template-columns: auto minmax(0, 1fr) auto;
      grid-template-areas: 'day day day' 'ico main amount' 'ico wallet amount' 'ico status actions';
      column-gap: 10px;
      padding: 9px 0;
      border-bottom: 1px dashed rgba(91, 71, 49, 0.4);
    }
    tbody tr.is-group-start {
      border-top: 0;
    }
    td {
      padding: 0;
      border: 0;
    }
    .date-col {
      display: none;
    }
    tbody tr.is-group-start::before {
      content: attr(data-day);
      grid-area: day;
      margin: 0 0 6px;
      font: 700 13px var(--rpg-font-display);
      letter-spacing: 0.04em;
      color: var(--rpg-ink-red);
    }
    .ico-col {
      grid-area: ico;
      width: auto;
      align-self: start;
    }
    .main-col {
      grid-area: main;
      min-width: 0;
    }
    .wallet-col {
      grid-area: wallet;
      min-width: 0;
      font-size: 12.5px;
    }
    .amount-col {
      grid-area: amount;
      align-self: start;
    }
    .status-col {
      grid-area: status;
      width: auto;
    }
    td.actions {
      grid-area: actions;
      width: auto;
    }
    .main-col b {
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    tbody tr:hover td {
      background: none;
    }
  }
`;

/** «2026-11-30» → { day: «30.11», year: «2026», full: «30.11.2026» } — text of the server date only. */
export function journalDate(iso: string): { readonly day: string; readonly year: string; readonly full: string } {
  const [year, month, day] = iso.split('-');
  if (!year || !month || !day) {
    return { day: iso, year: '', full: iso };
  }
  return { day: `${day}.${month}`, year, full: `${day}.${month}.${year}` };
}
