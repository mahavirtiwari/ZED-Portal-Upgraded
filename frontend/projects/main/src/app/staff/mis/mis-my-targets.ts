import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { staffCrumbs } from '../staff-crumbs';
import { MisEntriesDrawer, MisEntriesTarget } from './mis-entries-drawer';
import { MisMyActions } from './mis-my-actions';
import { MisUploadDrawer } from './mis-upload-drawer';
import { MIS_MY_API, MisHistory, MisOption, MisScoreRow, fyLabel, kindText, misAmount, misPercent, monthLabel, ragText } from './mis.api';

/** GET api/staff/mis-my (MisMyController.MyResponse). */
export interface MisMyResponse {
  owner: { ownerId: number; name: string; designation: string | null; email: string | null; mobileNo: string | null };
  fyStart: number;
  fyLabel: string;
  fys: number[];
  indicators: { score: MisScoreRow; history: MisHistory }[];
  states: MisOption[];
  unavailable: string[];
}

/**
 * 2026-12-03 (approved MIS module): My Targets, the page of an owner of indicators who has a portal login: its indicators with the
 * year's target, what is achieved so far, the RAG and the projection; the monthly values of the indicators it enters (with a remark
 * and an optional proof) and the monthly note and action of each, in the right panel. 2026-12-05 (migration 0140): its action items
 * of the review meetings with their ATR (mis-my-actions.ts) and the monthly Excel upload of its values.
 */
@Component({
  selector: 'zed-mis-my-targets',
  imports: [PageHead, TextPipe, FormsModule, MisEntriesDrawer, MisMyActions, MisUploadDrawer],
  template: `
    <zed-page-head [crumbs]="crumbs()" [title]="'My Targets' | t: 'staff.mis.my.title'" [subtitle]="subtitle()" [level]="1">
      @if (entersValues()) {
        <button type="button" class="btn btn-primary my-head-btn" (click)="uploading.set(true)">{{ 'Upload values (Excel)' | t: 'staff.mis.upload.openButton' }}</button>
      }
    </zed-page-head>
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
    <div class="my-box my-bar">
      <div>
        <label class="form-label" for="my-fy">{{ 'Financial year' | t: 'staff.mis.filter.year' }}</label>
        <select id="my-fy" class="form-select" [ngModel]="fy()" (ngModelChange)="pick(+$event)">
          @for (y of data()?.fys ?? []; track y) { <option [value]="y">{{ fyText(y) }}</option> }
        </select>
      </div>
      @if (data()?.unavailable?.length) {
        <p class="my-note">{{ 'Not counted now: {measures}.' | t: 'staff.mis.report.unavailable' : { measures: data()!.unavailable.join(', ') } }}</p>
      }
    </div>
    @if (data(); as d) {
      <section class="my-box">
        <table class="table table-zed my-table">
          <thead><tr>
            <th>{{ 'Indicator' | t: 'staff.mis.column.indicator' }}</th>
            <th class="num">{{ 'Target' | t: 'staff.mis.column.target' }}</th>
            <th class="num">{{ 'Achieved' | t: 'staff.mis.column.achieved' }}</th>
            <th class="num">{{ '%' | t: 'staff.mis.column.percent' }}</th>
            <th>{{ 'RAG' | t: 'staff.mis.column.rag' }}</th>
            <th>{{ 'Projected' | t: 'staff.mis.column.projected' }}</th>
            <th>{{ 'Latest note' | t: 'staff.mis.my.latestNote' }}</th>
            <th></th>
          </tr></thead>
          <tbody>
            @for (i of d.indicators; track i.score.indicatorId) {
              <tr [attr.data-indicator]="i.score.code">
                <td>{{ i.score.name }}<small class="sub">{{ i.score.goalName }} · {{ kind(i.score.kind) }}</small></td>
                <td class="num">{{ amount(i.score.target, i.score.unit) }}</td>
                <td class="num">{{ amount(i.score.achieved, i.score.unit) }}</td>
                <td class="num">{{ percent(i.score.percent) }}</td>
                <td><span [class]="'chip ' + (i.score.rag ?? 'none')">{{ rag(i.score.rag) }}</span></td>
                <td>{{ amount(i.score.projected, i.score.unit) }} <span [class]="'chip ' + (i.score.projectedRag ?? 'none')">{{ rag(i.score.projectedRag) }}</span></td>
                <td>{{ latest(i.history) }}</td>
                <td><button type="button" class="btn btn-primary my-open" (click)="open(i.score)">
                  {{ i.score.kind === 'Owner' ? ('Values and notes' | t: 'staff.mis.targets.valuesButton') : ('Notes' | t: 'staff.mis.targets.notesButton') }}</button></td>
              </tr>
            } @empty {
              <tr><td colspan="8"><div class="no-data">{{ 'No indicators are given to you' | t: 'staff.mis.my.none' }}</div></td></tr>
            }
          </tbody>
        </table>
      </section>
    } @else if (loading()) {
      <p class="my-note">{{ 'Loading…' | t: 'staff.mis.my.loading' }}</p>
    }
    @if (data()) { <zed-mis-my-actions /> }
    @if (uploading()) {
      <zed-mis-upload-drawer [api]="api" (closed)="uploading.set(false)" (saved)="load()" />
    }
    @if (entriesOf(); as e) {
      <zed-mis-entries-drawer [api]="api" [indicator]="e" [fy]="fy()" [fys]="data()?.fys ?? []" [states]="data()?.states ?? []" (closed)="entriesOf.set(null)" (changed)="load()" />
    }
  `,
  styles: `
    :host { display: block; padding: 4px 2px 10px; }
    .my-box { background: #fff; border: 1px solid #dde7e8; border-radius: 14px; box-shadow: 0 3px 10px rgba(16, 61, 64, .06); padding: 12px 18px; margin-bottom: 16px; }
    .my-bar { display: flex; flex-wrap: wrap; gap: 10px 20px; align-items: flex-end; }
    .my-bar > div { width: 220px; }
    .form-label { display: block; margin-bottom: 5px; font-size: 11.5px; font-weight: 600; color: #6f8487; }
    .form-select { height: 38px; font-size: 13px; }
    .my-note { margin: 0; font-size: 13px; color: #8a5a00; }
    .my-table { margin: 0; font-size: 12.5px; width: 100%; }
    .my-table td, .my-table th { padding: 7px 8px; vertical-align: middle; overflow-wrap: anywhere; }
    .my-table .num { text-align: right; }
    .sub { display: block; font-size: 11px; color: #6f8487; }
    .chip { display: inline-block; padding: 2px 9px; border-radius: 12px; font-size: 11.5px; font-weight: 700; white-space: nowrap; background: #edf1f1; color: #4b6064; }
    .chip.green { background: #e3f3e9; color: #2e7d4f; }
    .chip.amber { background: #fcf1dc; color: #94600f; }
    .chip.red { background: #fbe6e4; color: #c0392b; }
    .my-open { font-size: 12.5px; padding: 4px 12px; text-transform: none; }
    .my-head-btn { display: inline-flex; align-items: center; height: 36px; padding: 0 14px; border-radius: 9px; font-size: 13px; font-weight: 700; text-transform: none; }
  `,
})
export class MisMyTargetsPage {
  private readonly http = inject(HttpClient);

  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.mis.my.crumb', 'My Targets') }));
  protected readonly data = signal<MisMyResponse | null>(null);
  protected readonly fy = signal(0);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly entriesOf = signal<MisEntriesTarget | null>(null);
  /** 2026-12-05 (0140): the monthly Excel upload's panel, for an owner of indicators it enters. */
  protected readonly uploading = signal(false);
  protected readonly entersValues = computed(() => (this.data()?.indicators ?? []).some((i) => i.score.kind === 'Owner'));

  protected readonly api = MIS_MY_API;
  protected readonly amount = misAmount;
  protected readonly percent = misPercent;
  protected readonly rag = ragText;
  protected readonly kind = kindText;
  protected readonly fyText = fyLabel;

  protected readonly subtitle = computed(() => {
    const o = this.data()?.owner;
    if (!o) return '';
    return o.designation ? `${o.name} · ${o.designation} · ${this.data()!.fyLabel}` : `${o.name} · ${this.data()!.fyLabel}`;
  });

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      const params: Record<string, string> = this.fy() ? { fy: String(this.fy()) } : {};
      const d = await firstValueFrom(this.http.get<MisMyResponse>(MIS_MY_API, { params }));
      this.data.set(d);
      this.fy.set(d.fyStart);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected pick(fy: number): void {
    this.fy.set(fy);
    void this.load();
  }

  protected latest(h: MisHistory): string {
    const n = [...h.notes].sort((a, b) => b.monthStart.localeCompare(a.monthStart))[0];
    return n ? `${monthLabel(n.monthStart)}: ${n.note}` : '–';
  }

  protected open(s: MisScoreRow): void {
    this.entriesOf.set({ indicatorId: s.indicatorId, name: s.name, kind: s.kind, unit: s.unit, targetScope: s.targetScope });
  }
}
