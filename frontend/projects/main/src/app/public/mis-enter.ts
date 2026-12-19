import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../content/page-text';
import { PublicLayout } from '../msme/public-layout/public-layout';
import { linkTokenHeaders, takeLinkToken } from './link-token';
import { MIS_LINK_API, MisActionStatus, MisMyAction, MisOption, actionStatusText, dayText, misAmount } from '../staff/mis/mis.api';

/** GET api/mis-link (MisLinkController.LinkResponse). */
export interface MisLinkResponse {
  ownerName: string;
  month: string;
  monthStart: string;
  expiresOn: string;
  frozen: boolean;
  indicators: {
    indicatorId: number; code: string; name: string; goalName: string; unit: string; targetScope: string; monthTarget: number | null;
    entries: { stateCode: string; stateName: string; achieved: number; remark: string | null; enteredOn: string }[];
    note: string | null; action: string | null;
  }[];
  actions: MisMyAction[];
  states: MisOption[];
}

interface ValueBox { achieved: number | null; remark: string; was: { achieved: number | null; remark: string } }
interface NoteBox { note: string; action: string; was: string }
interface AtrBox { atr: string; status: MisActionStatus }
interface AtrState { busy?: boolean; message?: string; error?: string }

/**
 * 2026-12-05 (owner e-mail links, migration 0141): the page of the monthly MIS link (/mis/enter?t=…) of an owner without a portal
 * login, without a sign-in or PIN: the month's value (and remark) of each of its indicators — a state-wise one per state — and the
 * month's note and action, saved together; and the Action Taken Report and status of each of its action items. The month is the
 * link's; the link stops working after its date.
 */
@Component({
  selector: 'zed-mis-enter',
  imports: [PublicLayout, TextPipe, FormsModule],
  template: `
    <zed-public-layout [title]="'ZED MIS: your figures' | t: 'public.misLink.title'">
      <div class="container me-page">
        @if (loading()) {
          <p class="text-muted">{{ 'Loading…' | t: 'public.misLink.loading' }}</p>
        } @else if (problem()) {
          <div class="zed-card"><div class="alert alert-warning mb-0" role="alert">{{ problem() }}</div></div>
        } @else if (data(); as d) {
          <p class="me-intro">{{ 'Dear {name}, please enter your figures for {month}. This link works until {date}.' | t: 'public.misLink.intro' : { name: d.ownerName, month: d.month, date: day(d.expiresOn) } }}</p>
          @if (d.frozen) {
            <div class="alert alert-info" role="status">{{ "This month's figures are frozen: the values can no longer be changed. You can still write notes and Action Taken Reports." | t: 'public.misLink.frozen' }}</div>
          }
          @if (d.indicators.length) {
            <section class="zed-card me-card">
              <h2>{{ 'My indicators' | t: 'public.misLink.indicatorsHeading' }}</h2>
              @for (i of d.indicators; track i.indicatorId) {
                <article class="me-ind" [attr.data-indicator]="i.code">
                  <h3>{{ i.name }}<small>{{ i.goalName }} · {{ 'Target for the month: {target}' | t: 'public.misLink.target' : { target: amount(i.monthTarget, i.unit) } }}</small></h3>
                  <table class="table table-zed me-table">
                    <thead><tr>
                      @if (i.targetScope === 'State') { <th>{{ 'State' | t: 'public.misLink.state' }}</th> }
                      <th>{{ 'Achieved' | t: 'public.misLink.achieved' }}</th>
                      <th>{{ 'Remark' | t: 'public.misLink.remark' }}</th>
                    </tr></thead>
                    <tbody>
                      @for (s of statesOf(i.targetScope); track s.code) {
                        @let box = value(i.indicatorId, s.code);
                        <tr>
                          @if (i.targetScope === 'State') { <td>{{ s.name }}</td> }
                          <td><input type="number" min="0" step="0.01" class="form-control me-num" [attr.aria-label]="('Achieved' | t: 'public.misLink.achieved') + ' ' + s.name"
                                     [disabled]="d.frozen" [(ngModel)]="box.achieved" /></td>
                          <td><input class="form-control" maxlength="1000" [attr.aria-label]="('Remark' | t: 'public.misLink.remark') + ' ' + s.name" [disabled]="d.frozen" [(ngModel)]="box.remark" /></td>
                        </tr>
                      }
                    </tbody>
                  </table>
                  @let n = note(i.indicatorId);
                  <div class="me-pair">
                    <div>
                      <label class="form-label" [for]="'me-note-' + i.indicatorId">{{ "The month's note" | t: 'public.misLink.note' }}</label>
                      <textarea class="form-control" rows="2" maxlength="2000" [id]="'me-note-' + i.indicatorId" [(ngModel)]="n.note"></textarea>
                    </div>
                    <div>
                      <label class="form-label" [for]="'me-action-' + i.indicatorId">{{ 'Action' | t: 'public.misLink.action' }}</label>
                      <textarea class="form-control" rows="2" maxlength="2000" [id]="'me-action-' + i.indicatorId" [(ngModel)]="n.action"></textarea>
                    </div>
                  </div>
                </article>
              }
              @if (saveError()) { <div class="alert alert-danger" role="alert">{{ saveError() }}</div> }
              @if (saveMessage()) { <div class="alert alert-success" role="status">{{ saveMessage() }}</div> }
              @for (p of problems(); track $index) { <p class="me-bad">{{ p }}</p> }
              <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="save()">{{ busy() ? ('Saving…' | t: 'public.misLink.saving') : ('Save my figures' | t: 'public.misLink.saveButton') }}</button>
            </section>
          }
          @if (d.actions.length) {
            <section class="zed-card me-card">
              <h2>{{ 'My action items' | t: 'public.misLink.actionsHeading' }}</h2>
              @for (a of d.actions; track a.item.actionId) {
                @let box = atr(a);
                <article class="me-ind" [attr.data-action]="a.item.actionId">
                  <h3>{{ a.item.agenda }}<small>{{ day(a.meetingDate) }} · {{ a.meetingTitle }}</small></h3>
                  <p class="me-text">{{ a.item.action }}</p>
                  <p class="me-text" [class.me-bad]="a.item.overdue">{{ 'Deadline: {date}' | t: 'public.misLink.deadline' : { date: day(a.item.deadline) } }}@if (a.item.overdue) { · {{ 'Overdue' | t: 'public.misLink.overdue' }} }</p>
                  <label class="form-label" [for]="'me-atr-' + a.item.actionId">{{ 'Action Taken Report (ATR)' | t: 'public.misLink.atr' }}</label>
                  <textarea class="form-control" rows="3" maxlength="4000" [id]="'me-atr-' + a.item.actionId" [(ngModel)]="box.atr"></textarea>
                  <div class="me-row">
                    <label class="visually-hidden" [for]="'me-st-' + a.item.actionId">{{ 'Status' | t: 'public.misLink.status' }}</label>
                    <select class="form-select me-status" [id]="'me-st-' + a.item.actionId" [(ngModel)]="box.status">
                      @for (s of statuses; track s) { <option [value]="s">{{ statusText(s) }}</option> }
                    </select>
                    <button type="button" class="btn btn-primary" [disabled]="atrState()[a.item.actionId]?.busy" (click)="saveAtr(a.item.actionId, box)">{{ 'Save ATR' | t: 'public.misLink.saveAtr' }}</button>
                  </div>
                  @if (atrState()[a.item.actionId]?.error; as e) { <p class="me-bad">{{ e }}</p> }
                  @if (atrState()[a.item.actionId]?.message; as m) { <p class="me-ok">{{ m }}</p> }
                </article>
              }
            </section>
          }
          @if (!d.indicators.length && !d.actions.length) {
            <div class="zed-card"><p class="mb-0">{{ 'Nothing to enter this month.' | t: 'public.misLink.nothing' }}</p></div>
          }
        }
      </div>
    </zed-public-layout>
  `,
  styles: `
    .me-page { max-width: 900px; margin: 0 auto 32px; }
    .me-intro { font-size: 14px; color: #3b4f52; }
    .me-card { margin-bottom: 18px; }
    .me-card h2 { margin: 0 0 12px; font-size: 17px; font-weight: 700; color: var(--zt-ink); }
    .me-ind { padding: 12px 0; border-top: 1px solid #edf3f3; overflow-wrap: anywhere; }
    .me-ind h3 { margin: 0 0 8px; font-size: 15px; font-weight: 700; color: var(--zt-ink); }
    .me-ind h3 small { display: block; margin-top: 2px; font-size: 12px; font-weight: 500; color: #6f8487; }
    .me-table { margin: 0 0 8px; font-size: 13px; width: 100%; }
    .me-table td, .me-table th { padding: 5px 8px; vertical-align: middle; }
    .me-num { max-width: 160px; }
    .form-label { display: block; margin: 8px 0 4px; font-size: 12px; font-weight: 600; color: #6f8487; }
    .form-control, .form-select { font-size: 13px; }
    .me-pair { display: grid; grid-template-columns: 1fr 1fr; gap: 0 12px; }
    .me-row { display: flex; flex-wrap: wrap; gap: 8px; margin-top: 8px; }
    .me-status { width: 180px; }
    .me-text { margin: 0 0 6px; font-size: 13px; color: var(--zt-ink); }
    .me-bad { margin: 6px 0; font-size: 13px; color: #c0392b; font-weight: 600; }
    .me-ok { margin: 6px 0; font-size: 13px; color: #2e7d4f; font-weight: 600; }
    @media (max-width: 575.98px) { .me-pair { grid-template-columns: 1fr; } }
  `,
})
export class MisEnterPage implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute).snapshot;
  /** 2026-12-19 (security audit L-10): #t= of new links, ?t= of earlier ones; taken out of the address (takeLinkToken). */
  private readonly token = takeLinkToken(this.route.queryParamMap.get('t'), this.route.fragment);

  protected readonly loading = signal(true);
  protected readonly data = signal<MisLinkResponse | null>(null);
  protected readonly problem = signal('');
  protected readonly busy = signal(false);
  protected readonly saveError = signal('');
  protected readonly saveMessage = signal('');
  protected readonly problems = signal<string[]>([]);
  protected readonly atrState = signal<Record<number, AtrState>>({});

  protected readonly amount = misAmount;
  protected readonly day = dayText;
  protected readonly statusText = actionStatusText;
  protected readonly statuses: MisActionStatus[] = ['Open', 'InProgress', 'Closed'];

  private values = new Map<string, ValueBox>();
  private notes = new Map<number, NoteBox>();
  private atrs = new Map<number, AtrBox>();

  async ngOnInit(): Promise<void> {
    await this.load();
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    try {
      const d = await firstValueFrom(this.http.get<MisLinkResponse>(MIS_LINK_API, { headers: linkTokenHeaders(this.token) }));
      this.values = new Map();
      this.notes = new Map();
      this.atrs = new Map();
      for (const i of d.indicators) {
        for (const e of i.entries) {
          const was = { achieved: e.achieved, remark: e.remark ?? '' };
          this.values.set(`${i.indicatorId}|${e.stateCode}`, { ...was, was });
        }
        this.notes.set(i.indicatorId, { note: i.note ?? '', action: i.action ?? '', was: `${i.note ?? ''}\u001f${i.action ?? ''}` });
      }
      this.data.set(d);
    } catch (err) {
      this.problem.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  /** The rows of an indicator: all India, or every state. */
  protected statesOf(scope: string): MisOption[] {
    return scope === 'State' ? this.data()?.states ?? [] : [{ code: '', name: t('public.misLink.allIndia', 'All India') }];
  }

  protected value(indicatorId: number, state: string): ValueBox {
    const key = `${indicatorId}|${state}`;
    let box = this.values.get(key);
    if (!box) this.values.set(key, (box = { achieved: null, remark: '', was: { achieved: null, remark: '' } }));
    return box;
  }

  protected note(indicatorId: number): NoteBox {
    let box = this.notes.get(indicatorId);
    if (!box) this.notes.set(indicatorId, (box = { note: '', action: '', was: '\u001f' }));
    return box;
  }

  protected atr(a: MisMyAction): AtrBox {
    let box = this.atrs.get(a.item.actionId);
    if (!box) this.atrs.set(a.item.actionId, (box = { atr: a.item.atr ?? '', status: a.item.status }));
    return box;
  }

  /** The values and notes changed on the page, in one call (the link's month). */
  protected async save(): Promise<void> {
    const entries = [...this.values.entries()]
      .filter(([, v]) => v.achieved !== null && `${v.achieved}` !== '' && (v.achieved !== v.was.achieved || v.remark.trim() !== v.was.remark.trim()))
      .map(([key, v]) => ({ indicatorId: Number(key.split('|')[0]), stateCode: key.split('|')[1], achieved: Number(v.achieved), remark: v.remark }));
    const notes = [...this.notes.entries()]
      .filter(([, n]) => n.note.trim() && `${n.note}\u001f${n.action}` !== n.was)
      .map(([indicatorId, n]) => ({ indicatorId, note: n.note, action: n.action }));
    this.saveError.set('');
    this.saveMessage.set('');
    this.problems.set([]);
    if (!entries.length && !notes.length) {
      this.saveError.set(t('public.misLink.nothingChanged', 'Nothing was changed.'));
      return;
    }
    this.busy.set(true);
    try {
      const r = await firstValueFrom(this.http.put<{ message: string; saved: number; problems: { indicatorId: number; stateCode: string | null; message: string }[] }>(
        `${MIS_LINK_API}/save`, { t: this.token, entries, notes }));
      const names = new Map((this.data()?.indicators ?? []).map((i) => [i.indicatorId, i.name]));
      const states = new Map((this.data()?.states ?? []).map((s) => [s.code, s.name]));
      this.problems.set(r.problems.map((p) => `${names.get(p.indicatorId) ?? ''}${p.stateCode ? ' · ' + (states.get(p.stateCode) ?? p.stateCode) : ''}: ${p.message}`));
      this.saveMessage.set(r.message);
      if (r.saved > 0) await this.load();
    } catch (err) {
      this.saveError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected async saveAtr(actionId: number, box: AtrBox): Promise<void> {
    const set = (v: AtrState) => this.atrState.update((all) => ({ ...all, [actionId]: v }));
    set({ busy: true });
    try {
      set({ message: (await firstValueFrom(this.http.put<MessageResponse>(`${MIS_LINK_API}/actions/${actionId}`, { t: this.token, atr: box.atr, status: box.status }))).message });
    } catch (err) {
      set({ error: apiErrorMessage(err) });
    }
  }
}
