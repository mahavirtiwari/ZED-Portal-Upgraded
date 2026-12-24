import { Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { AdminPortal } from '../admin-portal';
import { PagedView, PagerComponent } from '../pager';
import { TableExport } from '../table-export';
import { ToastService } from '../toast';
import { ExpenditureApi, ExpenditureCase, ExpenditureFilter, caseText, noRateText, rupees, shownDate } from './expenditure.api';
import { TextPipe, t } from '../../content/page-text';
import { baseZedId } from '../unit-email-search';

/** The "Cases" pop-up of an Expenditure row: each counted case with the date it counted and its frozen rate (Excel export). */
@Component({
  selector: 'zed-expenditure-cases',
  imports: [PagerComponent, TextPipe],
  styleUrl: './exp-dialog.scss',
  template: `
    <div class="xd-back" (click)="closed.emit()"></div>
    <div class="xd wide" role="dialog" aria-modal="true" aria-labelledby="xc-title">
      <div class="xd-head">
        <span class="xd-ico" aria-hidden="true">#</span>
        <div><h3 id="xc-title">{{ 'Cases · {title}' | t: 'staff.expenditure.cases.title' : { title: title() } }}</h3><small>{{ subtitle() }}</small></div>
        <button type="button" class="xd-x" data-dismiss [attr.aria-label]="'Close' | t: 'staff.expenditure.cases.closeAria'" (click)="closed.emit()">×</button>
      </div>
      <div class="xd-body">
        @if (error()) { <div class="alert alert-danger xd-err" role="alert">{{ error() }}</div> }
        @if (rows() === null) {
          <p role="status">{{ 'Loading…' | t: 'staff.expenditure.cases.loadingText' }}</p>
        } @else {
          @if (hasMilestones()) {
            <!-- 2026-12-10 (the user: "milestone-wise filters"): a consultant organisation's cases are milestones (M1-M3). -->
            <label class="xd-field xd-narrow"><span>{{ 'Milestone' | t: 'staff.expenditure.cases.milestone.label' }}</span>
              <select class="form-select" id="xcMilestone" (change)="milestone.set($any($event.target).value)">
                <option value="">{{ 'All milestones' | t: 'staff.expenditure.cases.milestone.all' }}</option>
                @for (m of milestones; track m) { <option [value]="m" [selected]="milestone() === m">{{ 'Milestone {number}' | t: 'staff.expenditure.cases.milestone.option' : { number: m } }}</option> }
              </select>
            </label>
          }
          <div class="table-responsive">
            <table class="table table-zed">
              <thead><tr><th>{{ 'ZED ID' | t: 'staff.expenditure.cases.column.zedId' }}</th><th>{{ 'Unit' | t: 'staff.expenditure.cases.column.unit' }}</th><th>{{ 'State' | t: 'staff.expenditure.cases.column.state' }}</th><th>{{ 'Case' | t: 'staff.expenditure.cases.column.case' }}</th><th>{{ 'Counted on' | t: 'staff.expenditure.cases.column.countedOn' }}</th><th class="num">{{ 'Rate' | t: 'staff.expenditure.cases.column.rate' }}</th></tr></thead>
              <tbody>
                @for (c of view.page(); track $index) {
                  <tr>
                    <td class="nowrap">{{ shownId(c.zedId) }}</td><td>{{ c.unitName || '—' }}</td><td>{{ c.state || '—' }}</td>
                    <td>{{ caseText(c) }}</td><td class="nowrap">{{ date(c.countedOn) }}</td><td class="num">{{ c.rate === null ? noRate() : money(c.rate) }}</td>
                  </tr>
                } @empty {
                  <tr><td colspan="6"><div class="no-data">{{ 'No case counted in this period.' | t: 'staff.expenditure.cases.empty' }}</div></td></tr>
                }
              </tbody>
            </table>
          </div>
          <!-- 2026-12-15 (approved design "Monthly invoices: built for many records"): the same paging when the list is long. -->
          @if (shown().length > 25) { <zed-pager [pager]="view" [sizes]="[25, 50, 100]" /> }
          @if (rows()!.length >= 2000) { <p class="xd-note">{{ 'The latest 2,000 cases are shown.' | t: 'staff.expenditure.cases.limitNote' }}</p> }
        }
      </div>
      <div class="xd-foot">
        <button type="button" class="btn btn-outline-primary" [disabled]="!shown().length" (click)="export()">{{ 'Export' | t: 'staff.expenditure.cases.exportButton' }}</button>
        <button type="button" class="btn btn-default" (click)="closed.emit()">{{ 'Close' | t: 'staff.expenditure.cases.closeButton' }}</button>
      </div>
    </div>
  `,
})
export class ExpenditureCasesDialog implements OnInit {
  protected readonly shownId = baseZedId;
  private readonly api = inject(ExpenditureApi);
  private readonly excel = inject(TableExport);
  private readonly toast = inject(ToastService);

  readonly filter = input.required<ExpenditureFilter>();
  readonly portal = input<AdminPortal | null>(null);
  readonly title = input('');
  readonly subtitle = input('');
  readonly closed = output<void>();

  protected readonly rows = signal<ExpenditureCase[] | null>(null);
  /** 2026-12-10: the milestone chosen ('' every one), offered when the cases are milestones; the export follows it. */
  protected readonly milestone = signal('');
  protected readonly milestones = ['1', '2', '3'];
  protected readonly hasMilestones = computed(() => (this.rows() ?? []).some((c) => c.kind === 'Milestone'));
  protected readonly shown = computed(() => (this.rows() ?? []).filter((c) => !this.milestone() || String(c.milestone ?? '') === this.milestone()));
  protected readonly view = new PagedView<ExpenditureCase>(this.shown, 25);
  protected readonly error = signal('');
  protected readonly money = rupees;
  protected readonly noRate = noRateText;
  protected readonly date = shownDate;

  ngOnInit(): void {
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      this.rows.set(await firstValueFrom(this.api.cases(this.filter(), this.portal())));
    } catch (e) {
      this.error.set(apiErrorMessage(e));
      this.rows.set([]);
    }
  }

  protected readonly caseText = caseText;

  protected async export(): Promise<void> {
    const rows = this.shown();
    try {
      await this.excel.xlsx(`expenditure-cases-${this.filter().partyId ?? ''}-${this.filter().level ?? ''}`, [{
        name: 'Cases',
        columns: [
          t('staff.expenditure.cases.export.column.zedId', 'ZED ID'), t('staff.expenditure.cases.export.column.unit', 'Unit'),
          t('staff.expenditure.cases.export.column.state', 'State'), t('staff.expenditure.cases.export.column.level', 'Level'),
          t('staff.expenditure.cases.export.column.case', 'Case'), t('staff.expenditure.cases.export.column.countedOn', 'Counted on'),
          t('staff.expenditure.cases.export.column.rate', 'Rate (₹, excl. GST)'),
        ],
        rows: rows.map((c) => [c.zedId, c.unitName, c.state, c.level, this.caseText(c), c.countedOn, c.rate ?? noRateText()]),
      }]);
    } catch (e) {
      this.toast.error(t('staff.expenditure.cases.toast.exportFailed', 'Export failed'), apiErrorMessage(e));
    }
  }
}
