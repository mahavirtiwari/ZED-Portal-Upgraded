import { Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { ConfirmDialog } from '../confirm-dialog';
import { staffCrumbs } from '../staff-crumbs';
import { ToastService } from '../toast';
import { SchemeAnswers, SchemeOnsiteReportView, SchemeSummary } from './scheme-parts';
import { SchemeDialogs, day, schemeAsks } from './scheme-shared';
import { SchemeDetail, SchemeVerificationApi } from './scheme-verification.api';

/** Phase 2: 'onsiteAllotment' / 'onsiteQc' are the onsite verification agency's. */
type Mode = 'admin' | 'allotment' | 'qc' | 'onsiteAllotment' | 'onsiteQc';
type DetailAction = 'allot' | 'resume' | 'adminReject' | 'accept' | 'reject' | 'approve' | 'back' | 'onsiteAllot' | 'rename' | 'onsiteRename';

/**
 * 2026-11-20 (incentive schemes, approved): one scheme application for the Master Admin (allot / re-allot, resume or reject one on
 * hold) and its agency (accept naming an assessor or reject; QC: approve an amount or back to the assessor): the facts, totals,
 * the answers and documents with the assessor's checks, and the history.
 */
@Component({
  selector: 'zed-staff-scheme-detail',
  imports: [RouterLink, PageHead, SchemeSummary, SchemeAnswers, SchemeOnsiteReportView, ConfirmDialog, TextPipe],
  host: { class: 'd-block' },
  template: `
    <zed-page-head [crumbs]="crumbs()" [title]="detail()?.application?.schemeName ?? ('Scheme application' | t: 'staff.schemeVerification.detail.title')"
                   [subtitle]="detail() ? detail()!.application.zedId + ' · ' + (detail()!.application.unitName ?? '') : null" />
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
    @if (detail(); as d) {
      <div class="sd-bar">
        <a routerLink=".." class="btn btn-default">{{ 'Back to the list' | t: 'staff.schemeVerification.detail.back' }}</a>
        <span class="me-auto"></span>
        @if (d.actions.adminReject) {
          <button type="button" class="btn btn-outline-danger" (click)="act('adminReject')">{{ 'Reject' | t: 'staff.schemeVerification.action.reject' }}</button>
        }
        @if (d.actions.allot) {
          <button type="button" class="btn btn-primary" (click)="act('allot')">{{ d.application.agency ? ('Re-allot' | t: 'staff.schemeVerification.action.reallot') : ('Allot' | t: 'staff.schemeVerification.action.allot') }}</button>
        }
        @if (d.actions.onsiteAllot) {
          <button type="button" class="btn btn-primary" (click)="act('onsiteAllot')">{{ d.onsite?.agency ? ('Re-allot onsite' | t: 'staff.schemeVerification.action.onsiteReallot') : ('Allot onsite' | t: 'staff.schemeVerification.action.onsiteAllot') }}</button>
        }
        @if (d.actions.onsiteRespond) {
          <button type="button" class="btn btn-outline-danger" (click)="act('reject')">{{ 'Reject' | t: 'staff.schemeVerification.action.reject' }}</button>
          <button type="button" class="btn btn-primary" (click)="act('accept')">{{ 'Accept' | t: 'staff.schemeVerification.action.accept' }}</button>
        }
        @if (d.actions.onsiteAssessor) {
          <button type="button" class="btn btn-outline-primary" (click)="act('onsiteRename')">{{ 'Re-allot' | t: 'staff.schemeVerification.action.reallot' }}</button>
        }
        @if (d.actions.onsiteQc) {
          <button type="button" class="btn btn-outline-primary" (click)="act('back')">{{ 'Back to verification officer' | t: 'staff.schemeVerification.action.back' }}</button>
          <button type="button" class="btn btn-primary" (click)="act('approve')">{{ 'Approve' | t: 'staff.schemeVerification.action.approve' }}</button>
        }
        @if (d.actions.hold) {
          <button type="button" class="btn btn-primary" (click)="act('resume')">{{ 'Resume' | t: 'staff.schemeVerification.action.resume' }}</button>
        }
        @if (d.actions.respond) {
          <button type="button" class="btn btn-outline-danger" (click)="act('reject')">{{ 'Reject' | t: 'staff.schemeVerification.action.reject' }}</button>
          <button type="button" class="btn btn-primary" (click)="act('accept')">{{ 'Accept' | t: 'staff.schemeVerification.action.accept' }}</button>
        }
        @if (d.actions.desktopAssessor) {
          <button type="button" class="btn btn-primary" (click)="act('rename')">{{ 'Re-allot' | t: 'staff.schemeVerification.action.reallot' }}</button>
        }
        @if (d.actions.qc) {
          <button type="button" class="btn btn-outline-primary" (click)="act('back')">{{ 'Back to verification officer' | t: 'staff.schemeVerification.action.back' }}</button>
          <button type="button" class="btn btn-primary" (click)="act('approve')">{{ 'Approve' | t: 'staff.schemeVerification.action.approve' }}</button>
        }
      </div>
      <zed-scheme-summary [detail]="d" />
      @if (d.onsite; as o) { <zed-scheme-onsite-report [report]="o" [status]="d.application.status" /> }
      <zed-scheme-answers [sections]="d.sections" [earlierClaim]="!d.application.datesCheckedFrom" />
      @if (d.history.length) {
        <section class="zed-card sd-hist" aria-labelledby="sd-hist-h">
          <h4 id="sd-hist-h">{{ 'History' | t: 'staff.schemeVerification.detail.history' }}</h4>
          <ul>
            @for (h of d.history; track $index) { <li><small>{{ day(h.on) }}</small> {{ h.text }}</li> }
          </ul>
        </section>
      }
    }
    @if (dialogs.current(); as dlg) {
      <zed-confirm-dialog [ask]="dlg.ask" [busy]="dialogs.busy()" [failed]="dialogs.failed()" inputId="sd-dialog-text" (decided)="dialogs.confirm($event)" (cancel)="dialogs.close()" />
    }
    @if (loading()) { <div class="loadingdiv"><div class="loader"></div></div> }
  `,
  styles: `
    .sd-bar { display: flex; flex-wrap: wrap; gap: 10px; align-items: center; margin-bottom: 14px; }
    .sd-hist { padding: 16px 20px; }
    .sd-hist h4 { font-size: 16px; }
    .sd-hist ul { margin: 0; padding-left: 18px; font-size: 13px; }
    .sd-hist small { color: #5f6f70; margin-right: 6px; }
    .loadingdiv { position: fixed; inset: 0; background: rgba(0,0,0,.35); display: flex; align-items: center; justify-content: center; z-index: 2000; }
  `,
})
export class SchemeDetailPage {
  private readonly api = inject(SchemeVerificationApi);
  private readonly route = inject(ActivatedRoute);
  private readonly mode: Mode = (this.route.snapshot.data['mode'] as Mode) ?? 'admin';
  private readonly id = Number(this.route.snapshot.paramMap.get('id'));
  protected readonly detail = signal<SchemeDetail | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly dialogs = new SchemeDialogs(inject(ToastService), () => this.load());
  protected readonly day = day;

  private readonly onsite = this.mode === 'onsiteAllotment' || this.mode === 'onsiteQc';

  protected readonly crumbs = computed(() => {
    const list = this.mode === 'allotment' ? t('staff.schemeVerification.allotment.title', 'Scheme Allotment')
      : this.mode === 'qc' ? t('staff.schemeVerification.qc.title', 'Scheme QC')
      : this.mode === 'onsiteAllotment' ? t('staff.schemeVerification.onsiteAllotment.title', 'Scheme Onsite Allotment')
      : this.mode === 'onsiteQc' ? t('staff.schemeVerification.onsiteQc.title', 'Scheme Onsite QC')
      : t('staff.schemeVerification.admin.title', 'Scheme Applications');
    return staffCrumbs({ label: list, link: '..' }, { label: this.detail()?.application.zedId ?? String(this.id) });
  });

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      this.detail.set(await firstValueFrom(this.api.detail(this.mode === 'admin' ? 'admin' : this.onsite ? 'onsite' : 'agency', this.id)));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected async act(key: DetailAction): Promise<void> {
    const d = this.detail();
    if (!d) return;
    const a = d.application;
    const o = this.onsite;
    // The onsite QC approves on the claim verified onsite.
    const eligible = o ? (d.onsite?.eligible ?? d.totals.eligible) : d.totals.eligible;
    const ref = { id: a.id, zedId: a.zedId, unitName: a.unitName, schemeName: a.schemeName, agency: a.agency?.userId ?? null, eligibleAmount: eligible,
      onsiteAgency: d.onsite?.agency?.userId ?? null, status: a.status };
    this.loading.set(true);
    try {
      const dlg = key === 'allot' ? await schemeAsks.allot(this.api, ref)
        : key === 'onsiteAllot' ? await schemeAsks.onsiteAllot(this.api, ref)
        : key === 'resume' ? schemeAsks.resume(this.api, ref)
        : key === 'adminReject' ? schemeAsks.adminReject(this.api, ref)
        : key === 'accept' ? (o ? await schemeAsks.accept(this.api, ref, true) : await schemeAsks.accept(this.api, ref))
        : key === 'rename' ? await schemeAsks.accept(this.api, ref, false, true)
        : key === 'onsiteRename' ? await schemeAsks.accept(this.api, ref, true, true)
        : key === 'reject' ? (o ? await schemeAsks.agencyReject(this.api, ref, true) : await schemeAsks.agencyReject(this.api, ref))
        : key === 'approve' ? await schemeAsks.approve(this.api, ref, o)
        : o ? schemeAsks.back(this.api, ref, true) : schemeAsks.back(this.api, ref);
      this.dialogs.open(dlg.ask, dlg.run);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
