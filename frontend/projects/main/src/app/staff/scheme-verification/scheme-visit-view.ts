import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, input } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { day, money } from './scheme-shared';
import { SchemeOnsitePhoto, SchemeOnsiteReport, SchemeVisitAnswer, SchemeVisitItem } from './scheme-verification.api';

interface Row { answer: SchemeVisitAnswer; claim: string }
interface Tech { item: SchemeVisitItem; photos: SchemeOnsitePhoto[]; rows: Row[]; changed: boolean }

/**
 * 2026-12-30 (the user, rule 64; approved design): the onsite visit that works like the site assessment, for the onsite agency's quality check
 * and the Master Admin: who was present, the punches with the face check, the final checklist, the amounts technology by technology with the
 * reason of a change, each technology's seven pictures and answers (in the claim, the verifier's mark, found at the visit) and the bank account.
 */
@Component({
  selector: 'zed-scheme-visit',
  imports: [NgTemplateOutlet, TextPipe],
  template: `
    @let v = visit();
    <div class="sv-two">
      <div class="sv-scroll">
        <h5>{{ 'Who was present' | t: 'staff.schemeVerification.visit.present' }}</h5>
        <table class="table sv-table">
          <thead><tr><th scope="col">{{ 'Name' | t: 'staff.schemeVerification.visit.name' }}</th><th scope="col">{{ 'Designation' | t: 'staff.schemeVerification.visit.designation' }}</th></tr></thead>
          <tbody>
            @for (p of v.participants; track $index) { <tr><td class="sv-first">{{ p.name }}</td><td>{{ p.designation }}</td></tr> }
            @empty { <tr><td colspan="2">{{ 'No opening meeting was held.' | t: 'staff.schemeVerification.visit.noMeeting' }}</td></tr> }
          </tbody>
        </table>
      </div>
      <dl class="sv-facts">
        <div><dt>{{ 'Punch in' | t: 'staff.schemeVerification.visit.punchIn' }}</dt><dd data-punch="in">{{ punch(report().visitStartedOn, v.faceIn) }}</dd></div>
        <div><dt>{{ 'Punch out' | t: 'staff.schemeVerification.visit.punchOut' }}</dt><dd data-punch="out">{{ punch(v.endedOn, v.faceOut) }}</dd></div>
        <div><dt>{{ 'Opening meeting' | t: 'staff.schemeVerification.visit.meeting' }}</dt><dd>{{ when(v.meetingOn) }}</dd></div>
        <div><dt>{{ 'Final checklist' | t: 'staff.schemeVerification.visit.checklist' }}</dt>
          <dd>
            @if (v.checklist.length) { <ol class="sv-ticks">@for (c of v.checklist; track $index) { <li>{{ c }}</li> }</ol> } @else { – }
          </dd></div>
      </dl>
    </div>
    @if (v.meetingRemarks) { <p class="sv-text"><b>{{ 'Remarks of the opening meeting' | t: 'staff.schemeVerification.visit.meetingRemarks' }}:</b> {{ v.meetingRemarks }}</p> }

    @if (visitPhotos().length) {
      <h5>{{ 'Attendance, unit and meeting' | t: 'staff.schemeVerification.visit.visitPhotos' }}</h5>
      <ul class="sv-photos">
        @for (p of visitPhotos(); track p.photoId) {
          <li><a [href]="p.url" target="_blank" rel="noopener"><img [src]="p.url" [alt]="label(p)" loading="lazy" /></a><span>{{ label(p) }}</span>
            @if (p.notConfirmed) { <span class="sv-real" data-photo-unconfirmed>{{ 'Not confirmed as real' | t: 'staff.photoCaption.notConfirmed' }}</span> }
            @if (p.latitude && p.longitude) { <small>{{ p.latitude }}, {{ p.longitude }}</small> }
            @if (p.timeStamp) { <small>{{ p.timeStamp }}</small> }</li>
        }
      </ul>
    }

    <h5>{{ 'Amounts' | t: 'staff.schemeVerification.visit.amounts' }}</h5>
    <div class="sv-scroll">
      <table class="table sv-table" data-visit-amounts>
        <thead><tr>
          <th scope="col">{{ 'Item' | t: 'staff.schemeVerification.visit.item' }}</th>
          <th scope="col" class="sv-num">{{ 'Claimed (Rs.)' | t: 'staff.schemeVerification.visit.claimed' }}</th>
          <th scope="col" class="sv-num">{{ 'Verified (Rs.)' | t: 'staff.schemeVerification.visit.verified' }}</th>
          <th scope="col">{{ 'Reason for the change' | t: 'staff.schemeVerification.visit.reason' }}</th>
        </tr></thead>
        <tbody>
          @for (x of amounts(); track x.item.key; let i = $index) {
            <tr [class.sv-changed]="x.changed">
              <td class="sv-first">{{ i + 1 }}. {{ x.item.title }}</td><td class="sv-num" [attr.data-l]="'Claimed (Rs.)' | t: 'staff.schemeVerification.visit.claimed'">{{ money(x.item.claimed) }}</td><td class="sv-num" [attr.data-l]="'Verified (Rs.)' | t: 'staff.schemeVerification.visit.verified'">{{ money(x.item.verified) }}</td>
              <td [attr.data-l]="'Reason for the change' | t: 'staff.schemeVerification.visit.reason'">{{ x.item.reason || (x.changed ? '–' : ('No change' | t: 'staff.schemeVerification.visit.noChange')) }}</td>
            </tr>
          }
          <tr class="sv-total"><td class="sv-first">{{ 'Total' | t: 'staff.schemeVerification.visit.total' }}</td><td class="sv-num" [attr.data-l]="'Claimed (Rs.)' | t: 'staff.schemeVerification.visit.claimed'">{{ money(totals().claimed) }}</td><td class="sv-num" data-visit-total [attr.data-l]="'Verified (Rs.)' | t: 'staff.schemeVerification.visit.verified'">{{ money(totals().verified) }}</td><td class="sv-none"></td></tr>
        </tbody>
      </table>
    </div>

    @for (x of items(); track x.item.key; let i = $index) {
      <section class="sv-item" [attr.data-visit-item]="x.item.key">
        <h5>{{ i + 1 }}. {{ x.item.title }}</h5>
        @if (x.photos.length) {
          <ul class="sv-photos">
            @for (p of x.photos; track p.photoId) {
              <li><a [href]="p.url" target="_blank" rel="noopener"><img [src]="p.url" [alt]="p.title ?? ''" loading="lazy" /></a><span>{{ p.point || p.title }}</span>
                @if (p.latitude && p.longitude) { <small>{{ p.latitude }}, {{ p.longitude }}</small> }
                @if (p.timeStamp) { <small>{{ p.timeStamp }}</small> }</li>
            }
          </ul>
        } @else { <p class="sub">{{ 'No picture was taken.' | t: 'staff.schemeVerification.visit.noPictures' }}</p> }
        @if (x.item.technology && (x.item.make || x.item.model || x.item.serial)) {
          <dl class="sv-facts sv-label">
            <div><dt>{{ 'Make on the label' | t: 'staff.schemeVerification.visit.make' }}</dt><dd>{{ x.item.make || '–' }} @if (x.item.makeMatches === false) { <span class="chip is-bad">{{ 'Not as claimed' | t: 'staff.schemeVerification.visit.differs' }}</span> }</dd></div>
            <div><dt>{{ 'Model on the label' | t: 'staff.schemeVerification.visit.model' }}</dt><dd>{{ x.item.model || '–' }} @if (x.item.modelMatches === false) { <span class="chip is-bad">{{ 'Not as claimed' | t: 'staff.schemeVerification.visit.differs' }}</span> }</dd></div>
            <div><dt>{{ 'Serial number' | t: 'staff.schemeVerification.visit.serial' }}</dt><dd data-serial>{{ x.item.serial || '–' }}</dd></div>
          </dl>
        }
        @if (x.rows.length) { <ng-container [ngTemplateOutlet]="answers" [ngTemplateOutletContext]="{ $implicit: x.rows }" /> }
      </section>
    }

    @if (bank().length) {
      <section class="sv-item" data-visit-bank>
        <h5>{{ 'Bank account (one for the claim)' | t: 'staff.schemeVerification.visit.bank' }}</h5>
        <ng-container [ngTemplateOutlet]="answers" [ngTemplateOutletContext]="{ $implicit: bank() }" />
      </section>
    }

    <ng-template #answers let-rows>
      <div class="sv-scroll">
        <table class="table sv-table">
          <thead><tr>
            <th scope="col">{{ 'Field or document' | t: 'staff.schemeVerification.visit.field' }}</th><th scope="col">{{ 'In the claim' | t: 'staff.schemeVerification.visit.inClaim' }}</th>
            <th scope="col">{{ 'Verifier' | t: 'staff.schemeVerification.visit.verifier' }}</th><th scope="col">{{ 'Found at the visit' | t: 'staff.schemeVerification.visit.found' }}</th>
          </tr></thead>
          <tbody>
            @for (r of asRows(rows); track r.answer.path) {
              <tr [class.sv-no]="r.answer.status === 'No'">
                <td class="sv-first">{{ r.answer.label }}</td>
                <td [attr.data-l]="'In the claim' | t: 'staff.schemeVerification.visit.inClaim'"><span>
                  @for (f of r.answer.files; track f.name) { <a class="sv-file" [href]="f.url" target="_blank" rel="noopener">{{ 'View' | t: 'staff.schemeVerification.visit.view' }} {{ r.answer.files.length > 1 ? $index + 1 : '' }}</a> }
                  @empty { {{ r.claim }} }
                </span></td>
                <td [attr.data-l]="'Verifier' | t: 'staff.schemeVerification.visit.verifier'">
                  @if (r.answer.status) { <span [class]="'chip ' + (r.answer.status === 'Yes' ? 'is-good' : 'is-bad')">{{ r.answer.status === 'Yes' ? ('Valid' | t: 'staff.schemeVerification.answers.valid') : ('Not valid' | t: 'staff.schemeVerification.answers.notValid') }}</span> }
                  @else { <span class="sub">{{ 'Not checked' | t: 'staff.schemeVerification.answers.unchecked' }}</span> }
                </td>
                <td [attr.data-l]="'Found at the visit' | t: 'staff.schemeVerification.visit.found'">{{ r.answer.found || '–' }}</td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    </ng-template>
  `,
  styles: `
    h5 { font-size: 14px; color: var(--zt-dark); margin: 16px 0 8px; }
    .sv-two { display: grid; grid-template-columns: minmax(0, 3fr) minmax(0, 2fr); gap: 0 24px; }
    .sv-facts { display: grid; gap: 10px; margin: 16px 0 0; align-content: start; }
    .sv-facts dt { font-size: 12px; color: #5f6f70; font-weight: 500; }
    .sv-facts dd { margin: 0; font-size: 13.5px; }
    .sv-label { grid-template-columns: repeat(auto-fill, minmax(180px, 1fr)); margin: 10px 0; }
    .sv-ticks { margin: 0; padding-left: 18px; font-size: 12.5px; }
    .sv-text { font-size: 13px; white-space: pre-wrap; margin: 8px 0; }
    .sv-scroll { overflow-x: auto; }
    .sv-table { margin: 0; }
    .sv-table td { font-size: 13.5px; overflow-wrap: anywhere; }
    .sv-num { text-align: right; white-space: nowrap; }
    .sv-total td { font-weight: 600; background: var(--zt-pale); }
    tr.sv-no > td, tr.sv-changed > td { background: #fdf6ec; }
    .sv-file { margin-right: 10px; color: var(--zt-dark); font-weight: 600; text-decoration: underline; }
    .chip { display: inline-block; border-radius: 12px; padding: 2px 10px; font-size: 12px; font-weight: 700; }
    .chip.is-good { background: #e3f4e8; color: #1e7a3c; }
    .chip.is-bad { background: #fbe4e1; color: #b03a2e; }
    .sv-item { border-top: 1px solid #dde7e8; margin-top: 16px; }
    .sv-photos { list-style: none; padding: 0; margin: 0 0 10px; display: grid; grid-template-columns: repeat(auto-fill, minmax(140px, 1fr)); gap: 12px; }
    .sv-photos li { display: flex; flex-direction: column; gap: 2px; font-size: 12.5px; }
    .sv-photos img { width: 100%; height: 105px; object-fit: cover; border-radius: 8px; border: 1px solid #dde7e8; }
    .sv-real { align-self: flex-start; background: #fdebc8; color: #7a4a00; font-weight: 700; font-size: 11.5px; border-radius: 4px; padding: 0 6px; }
    .sv-photos small { color: #5f6f70; font-size: 11.5px; overflow-wrap: anywhere; }
    @media (max-width: 767.98px) {
      .sv-two { grid-template-columns: minmax(0, 1fr); }
      /* 2026-12-30: on a phone each row is a card with the column's name before its value, so that nothing is off the screen. */
      .sv-table:has([data-l]) thead, .sv-none { display: none; }
      .sv-table:has([data-l]) :is(tbody, tr, td) { display: block; text-align: left; white-space: normal; }
      .sv-table:has([data-l]) tr { padding: 8px 0; border-bottom: 1px solid #dde7e8; }
      .sv-table:has([data-l]) td { display: flex; gap: 10px; padding: 3px 12px; border: 0; }
      .sv-table:has([data-l]) td[data-l]::before { content: attr(data-l); flex: 0 0 116px; font-size: 12px; color: #5f6f70; }
      .sv-table:has([data-l]) td.sv-first { font-weight: 600; }
      .sv-table:has([data-l]) td.sv-none { display: none; }
      .sv-table:has([data-l]) :is(tr.sv-no, tr.sv-changed) { background: #fdf6ec; }
    }
  `,
})
export class SchemeVisitView {
  readonly report = input.required<SchemeOnsiteReport>();
  protected readonly visit = computed(() => this.report().visit!);
  protected readonly money = money;

  protected readonly items = computed<Tech[]>(() => this.visit().items.map((item) => ({
    item, photos: this.report().photos.filter((p) => p.kind === 'item' && p.item === item.key), rows: item.answers.map(row),
    changed: item.claimed !== null && item.claimed !== item.verified,
  })));
  protected readonly amounts = computed(() => this.items().filter((x) => x.item.claimed !== null));
  protected readonly totals = computed(() => this.amounts().reduce((s, x) => ({ claimed: s.claimed + (x.item.claimed ?? 0), verified: s.verified + (x.item.verified ?? 0) }), { claimed: 0, verified: 0 }));
  protected readonly bank = computed(() => this.visit().bank.map(row));
  protected readonly visitPhotos = computed(() => this.report().photos.filter((p) => p.kind !== 'item'));

  protected asRows(rows: unknown): Row[] {
    return rows as Row[];
  }

  protected when(v: string | null): string {
    if (!v) return '–';
    const d = new Date(v);
    return Number.isNaN(d.getTime()) ? '–' : `${day(v)}, ${d.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' })}`;
  }

  protected punch(on: string | null, face: string | null): string {
    return on ? `${this.when(on)}, ${faceText(face)}` : '–';
  }

  protected label(p: SchemeOnsitePhoto): string {
    switch (p.kind) {
      case 'selfie': return t('staff.schemeVerification.visit.selfieIn', 'Punch in selfie');
      case 'out': return t('staff.schemeVerification.visit.selfieOut', 'Punch out selfie');
      case 'meeting': return t('staff.schemeVerification.visit.meetingPhoto', 'Opening meeting');
      case 'site': return t('staff.schemeVerification.onsite.site', 'Site photo');
      default: return t('staff.schemeVerification.onsite.earlier', 'Earlier visit: {what}', { what: p.title ?? '' });
    }
  }
}

function row(answer: SchemeVisitAnswer): Row {
  const claim = !answer.value ? '–' : answer.type === 'amount' ? `Rs. ${money(Number(answer.value))}` : answer.type === 'date' ? day(answer.value) || answer.value : answer.value;
  return { answer, claim };
}

/** The face check of a punch in words. */
function faceText(face: string | null): string {
  switch (face) {
    case 'Match': return t('staff.schemeVerification.visit.face.match', 'face matched');
    case 'NoReference': return t('staff.schemeVerification.visit.face.noReference', 'no registered photo to match');
    case 'NotLive': return t('staff.schemeVerification.visit.face.notLive', 'not a live photo');
    case 'Mismatch': return t('staff.schemeVerification.visit.face.mismatch', 'face did not match');
    case 'NoFace': return t('staff.schemeVerification.visit.face.noFace', 'no face in the selfie');
    case 'MultipleFaces': return t('staff.schemeVerification.visit.face.multiple', 'more than one face in the selfie');
    default: return t('staff.schemeVerification.visit.face.unchecked', 'face not checked');
  }
}
