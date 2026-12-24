import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, input, output, signal } from '@angular/core';
import { apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { ASSESSMENT_SYSTEM } from '../assessment/assessment-shared';
import { QoObservation, QualityApi, aboutAgency, aboutLabels, refText, severityLabel, stateLabel, stepTitle } from './quality.api';
import { TextPipe, t } from '../../content/page-text';
import { baseZedId } from '../unit-email-search';

/**
 * 2026-11-16 (approved): one quality observation: severity, category, what and whom it is about, the text, its time
 * history (raised, replied, closed, reopened, with who and when), and the actions of the viewer (the agency's reply; the
 * ZED team's close / reopen). Used on the review pages' panel and on the Quality observations page.
 * 2026-11-17 (the user's staff design 14): the severity, category and status as chips, the parameter and whom it is about under
 * them; Reopen stays disabled until the reason is typed.
 * 2026-11-18 (the user: staff pages 'not aligned with SVG files', staff-14a rail): the severity and status chips on the first line
 * (the status no longer drops under a long title), the category on its own line; the close / reopen note a single-line field
 * with a grey Reopen beside it.
 * 2026-12-10 (the user: "Please improve the design of the page", Quality observations): a softer card, the unit as a tag, the
 * observation's text in its own box and the actions under a divider.
 * 2026-12-14 (the user: "Whenever we are clicking it is showing only Close. There is no follow-up… There could be two, three
 * follow-ups also, and maybe it will remain open"): the ZED team writes once and chooses "Send follow-up" (it stays open and goes
 * back to the agency, any number of rounds) or "Close observation"; the chip says where it stands (awaiting reply, follow-up n,
 * replied, closed); in the side panel the thread shows open, each follow-up numbered.
 */
@Component({
  selector: 'zed-qo-item',
  imports: [DatePipe, TextPipe],
  template: `
    @let o = item();
    <article class="qo" [attr.data-qo]="o.id" [attr.data-status]="o.status" [attr.data-follow]="o.followUps || null">
      <div class="qo-head">
        @if (selectable()) {
          <!-- 2026-12-14: ticked to close several together (the side panel's "Close selected"). -->
          <input type="checkbox" class="form-check-input qo-pick" [checked]="selected()" (change)="toggled.emit()"
            [attr.aria-label]="'Select observation {id} to close' | t: 'staff.quality.item.select.aria' : { id: o.id }" />
        }
        <span class="qo-chip" [attr.data-sev]="o.severity">{{ severityLabel(o.severity) }}</span>
        <span class="qo-status" [attr.data-status]="o.status" [attr.data-follow]="o.followUps || null" data-qo-state>{{ stateLabel(o, canRespond()) }}</span>
      </div>
      <b class="qo-cat">{{ o.category }}</b>
      @if (showUnit()) { <div class="qo-unit">{{ shownId(o.zedId) }} · {{ o.certification }}</div> }
      <!-- 2026-12-03: a section (opening meeting, site tour…) shows by its code in the Admin's wording. -->
      <div class="qo-ref" data-qo-ref>{{ refText(o, handholding) }}</div>
      <div class="qo-meta">
        {{ o.aboutName ? ('About {who}: {name}' | t: 'staff.quality.item.aboutNamed.label' : { who: aboutLabel(o), name: o.aboutName })
          : ('About {who}' | t: 'staff.quality.item.about.label' : { who: aboutLabel(o) }) }}
        @if (o.stage) { · {{ o.stage }}{{ o.stage === 'NC' && o.round ? ' ' + o.round : '' }} }
      </div>
      <p class="qo-text">{{ o.text }}</p>
      <button type="button" class="btn btn-link p-0 qo-toggle" [attr.aria-expanded]="open()" (click)="open.set(!open())">{{ open()
        ? ('Hide history ({count})' | t: 'staff.quality.item.hideHistory.button' : { count: o.history.length })
        : ('Show history ({count})' | t: 'staff.quality.item.showHistory.button' : { count: o.history.length }) }}</button>
      @if (open()) {
        <!-- 2026-11-26 (the user: "Check the UI"): a timeline in its own box, one step per line, the times as its footer. -->
        <div class="qo-hbox">
        <ol class="qo-history" data-qo-history>
          @for (h of o.history; track $index) {
            <li [attr.data-kind]="h.kind"><div class="qo-hline"><b>{{ stepTitle(o, $index) }}</b><span>{{ h.at | date: 'd MMM yyyy, h:mm a' }}</span><span>{{ h.byName || h.by }}</span></div>@if (h.text) { <div class="qo-htext">{{ h.text }}</div> }</li>
          }
        </ol>
        <div class="qo-times">
          <!-- 2026-11-21 (Assessment Agency UI audit, item 9): closed with no reply says so instead of "Reply in —". -->
          @if (o.replyHours == null && o.status === 'Closed') {
            {{ 'Closed without a reply · closed in {close}' | t: 'staff.quality.item.closedNoReply.label' : { close: hoursOf(o.closeHours) } }}
          } @else if (o.replyHours == null) {
            {{ 'No reply yet' | t: 'staff.quality.item.noReply.label' }}
          } @else {
            {{ 'Reply in {reply} · closed in {close}' | t: 'staff.quality.item.times.label' : { reply: hoursOf(o.replyHours), close: hoursOf(o.closeHours) } }}
          }
          @if (o.followUps) { {{ '· follow-ups {count}' | t: 'staff.quality.item.followUps.label' : { count: o.followUps } }} }
          @if (o.reopens) { {{ '· reopened {count}×' | t: 'staff.quality.item.reopens.label' : { count: o.reopens } }} }
        </div>
        </div>
      }
      @if (canRespond() && o.status !== 'Closed') {
        <!-- 2026-12-14 (the user: "follow-up should be there, reply properly"): whose turn it is, the follow-up being answered, and a
             reply box for each state: a reply (to follow-up N) while awaiting, "Add to your reply" once replied. -->
        <div class="qo-act qo-decide qo-answer" data-qo-answer [attr.data-turn]="o.status === 'Open' ? 'yours' : 'team'">
          <p class="qo-wait" data-qo-wait>{{ o.status === 'Open'
            ? (o.followUps ? ('The ZED team has sent follow-up {count}. Please reply.' | t: 'staff.quality.item.answer.followUp.hint' : { count: o.followUps })
              : ('The ZED team is waiting for your reply.' | t: 'staff.quality.item.answer.waiting.hint'))
            : ('You have replied. The ZED team will close the observation or send a follow-up. You can add to your reply.' | t: 'staff.quality.item.answer.replied.hint') }}</p>
          @if (o.status === 'Open' && lastFollowUp(o); as f) {
            <blockquote class="qo-quote" data-qo-quote><b>{{ 'Follow-up {count}' | t: 'staff.quality.step.followUpN.label' : { count: o.followUps } }}</b> {{ f }}</blockquote>
          }
          <textarea class="form-control" rows="2" maxlength="2000" [attr.aria-label]="'Reply to observation {id}' | t: 'staff.quality.item.reply.aria' : { id: o.id }"
            [placeholder]="o.status === 'Responded' ? ('Add to your reply' | t: 'staff.quality.item.replyMore.placeholder')
              : o.followUps ? ('Your reply to follow-up {count}' | t: 'staff.quality.item.replyFollowUp.placeholder' : { count: o.followUps })
              : ('Your reply' | t: 'staff.quality.item.reply.placeholder')"
            [value]="note()" (input)="note.set($any($event.target).value)"></textarea>
          <div class="qo-btns">
            <button type="button" class="btn btn-sm" [class.btn-primary]="o.status === 'Open'" [class.btn-outline-primary]="o.status !== 'Open'" data-qo-reply
              [disabled]="busy() || !note().trim()" (click)="act(api.respond(o.id, note().trim()))">{{ o.status === 'Open'
                ? (o.followUps ? ('Reply to follow-up {count}' | t: 'staff.quality.item.replyFollowUp.button' : { count: o.followUps }) : ('Reply' | t: 'staff.quality.item.reply.button'))
                : ('Add to reply' | t: 'staff.quality.item.replyMore.button') }}</button>
          </div>
        </div>
      } @else if (!canRespond() && !canClose() && o.status !== 'Closed') {
        <!-- 2026-12-14: a login that only reads the thread; 2026-12-22 the one it is about (the agency, or that assessor) replies. -->
        <p class="qo-wait qo-readonly" data-qo-wait>{{ o.status === 'Open' ? waitingHint(o)
          : ('Replied. The ZED team will close it or send a follow-up.' | t: 'staff.quality.item.readonly.replied.hint') }}</p>
      }
      @if (canClose() && o.status === 'Closed') {
        <div class="qo-act">
          <input type="text" class="form-control qo-note" maxlength="2000" [attr.aria-label]="'Note on observation {id}' | t: 'staff.quality.item.note.aria' : { id: o.id }"
            [placeholder]="'Why it is reopened' | t: 'staff.quality.item.reopen.placeholder'"
            [value]="note()" (input)="note.set($any($event.target).value)" />
          <!-- Reopen stays disabled until the reason is typed. -->
          <button type="button" class="btn btn-light btn-sm qo-reopen" [disabled]="busy() || !note().trim()" (click)="act(api.reopen(o.id, note().trim()))">{{ 'Reopen' | t: 'staff.quality.item.reopen.button' }}</button>
        </div>
      } @else if (canClose()) {
        <!-- 2026-12-14: one box, two ways: a follow-up keeps it open and asks for a reply again; Close ends it (the text its closing remark). -->
        <div class="qo-act qo-decide" data-qo-decide>
          <p class="qo-wait" data-qo-wait>{{ decideHint(o) }}</p>
          <textarea class="form-control" rows="2" maxlength="2000" [attr.aria-label]="'Follow-up or closing remark on observation {id}' | t: 'staff.quality.item.decide.aria' : { id: o.id }"
            [placeholder]="'Write a follow-up, or a closing remark (optional for Close)' | t: 'staff.quality.item.decide.placeholder'"
            [value]="note()" (input)="note.set($any($event.target).value)"></textarea>
          <div class="qo-btns">
            <button type="button" class="btn btn-primary btn-sm" data-qo-follow [disabled]="busy() || !note().trim()"
              [title]="note().trim() ? '' : ('Write the follow-up first' | t: 'staff.quality.item.followUp.title')"
              (click)="act(api.followUp(o.id, note().trim()))">{{ o.followUps
                ? ('Send follow-up {count}' | t: 'staff.quality.item.followUpN.button' : { count: o.followUps + 1 })
                : ('Send follow-up' | t: 'staff.quality.item.followUp.button') }}</button>
            <button type="button" class="btn btn-outline-primary btn-sm" data-qo-close [disabled]="busy()" (click)="act(api.close(o.id, note().trim() || null))">{{ 'Close observation' | t: 'staff.quality.item.closeObservation.button' }}</button>
          </div>
        </div>
      }
      @if (error()) { <div class="alert alert-danger py-1 mt-2 mb-0" role="alert">{{ error() }}</div> }
    </article>
  `,
  styles: `
    .qo { border: 1px solid #dde7e8; border-color: #d97706; border-radius: 12px; padding: 14px 16px; margin-bottom: 12px; background: #fff; box-shadow: 0 2px 8px rgba(16, 61, 64, 0.05); }
    .qo[data-status='Responded'] { border-color: var(--zt-mid2, #2a8a8c); }
    .qo[data-status='Closed'] { border-color: #2e9e57; }
    .qo[data-status='Open'][data-follow] { border-color: #b45309; }
    .qo-pick { width: 18px; height: 18px; margin: 0; cursor: pointer; }
    .qo-head { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
    .qo-chip { font-size: 11px; font-weight: 700; letter-spacing: 0.04em; text-transform: uppercase; border-radius: 10px; padding: 2px 9px; background: #eef2f2; color: #3f4754; }
    .qo-chip[data-sev='Minor'] { background: var(--zt-tint); color: var(--zt-dark, #1f5c61); }
    .qo-chip[data-sev='Major'] { background: #fdf3e1; color: #8a5a00; }
    .qo-chip[data-sev='Critical'] { background: #fdecec; color: #a8303a; }
    .qo-cat { display: block; margin-top: 8px; font-size: 14.5px; font-weight: 700; color: var(--zt-ink); overflow-wrap: anywhere; }
    .qo-status { margin-left: auto; font-size: 11px; font-weight: 700; letter-spacing: 0.04em; text-transform: uppercase; border-radius: 10px; padding: 2px 9px;
      background: #fdf3e1; color: #8a5a00; }
    .qo-status[data-status='Responded'] { background: var(--zt-tint); color: var(--zt-dark, #1f5c61); }
    .qo-status[data-status='Closed'] { background: #e3f4e8; color: #1e7d43; }
    .qo-status[data-status='Open'][data-follow] { background: #fde7d3; color: #8a3b00; }
    .qo-unit { display: inline-block; font-size: 12px; color: var(--zt-dark, #1f5c61); font-weight: 700; margin-top: 6px; padding: 1px 8px; border-radius: 6px; background: var(--zt-tint-2); }
    .qo-ref { font-size: 13px; font-weight: 600; color: #24393b; margin-top: 6px; overflow-wrap: anywhere; }
    .qo-meta { font-size: 12.5px; color: #5f6f70; margin-top: 2px; }
    .qo-text { margin: 10px 0 6px; padding: 8px 12px; border-radius: 8px; background: #f6f9f9; border-left: 3px solid #cfdcdc; font-size: 13.5px; color: var(--zt-ink); white-space: pre-line; overflow-wrap: anywhere; }
    .qo-toggle { font-size: 13px; font-weight: 600; color: var(--zt-dark, #1f5c61); text-decoration: none; }
    .qo-hbox { margin-top: 8px; padding: 10px 14px; border: 1px solid #e3eaea; border-radius: 10px; background: #f6f9f9; max-width: 760px; }
    .qo-history { list-style: none; margin: 0; padding: 0; font-size: 12.5px; color: #3f4754; }
    .qo-history li { position: relative; padding: 0 0 10px 20px; }
    .qo-history li::before { content: ''; position: absolute; left: 3px; top: 5px; width: 9px; height: 9px; border-radius: 50%; background: var(--zt-mid2, #2a8a8c); }
    .qo-history li:not(:last-child)::after { content: ''; position: absolute; left: 7px; top: 16px; bottom: 0; width: 1px; background: #cfdcdc; }
    .qo-history li[data-kind='Closed']::before { background: #2e9e57; }
    .qo-history li[data-kind='Reopened']::before, .qo-history li[data-kind='FollowUp']::before { background: #d97706; }
    .qo-history li[data-kind='Responded'] .qo-htext { padding: 6px 10px; border-radius: 8px; background: #fff; border: 1px solid #e3eaea; }
    .qo-history li[data-kind='FollowUp'] .qo-htext { padding: 6px 10px; border-radius: 8px; background: #fdf8ef; border: 1px solid #f3e3c4; }
    .qo-hline { display: flex; flex-wrap: wrap; gap: 2px 10px; align-items: baseline; }
    .qo-hline b { color: var(--zt-ink); }
    .qo-hline span { color: #5f6f70; }
    .qo-htext { margin-top: 3px; color: var(--zt-ink); white-space: pre-line; overflow-wrap: anywhere; }
    .qo-times { font-size: 12px; color: #5f6f70; padding-top: 8px; border-top: 1px dashed #d5e0e0; }
    .qo-act { display: flex; gap: 8px; align-items: flex-start; margin-top: 10px; padding-top: 10px; border-top: 1px solid #edf2f2; }
    .qo-act textarea { min-height: 0; height: auto; font-size: 13px; border-radius: 8px; }
    .qo-act .qo-note { height: 34px; font-size: 13px; border-radius: 8px; }
    .qo-act .qo-reopen { min-width: 80px; height: 34px; background: #e3e9e9; border-color: #e3e9e9; color: var(--zt-ink); }
    .qo-act .btn-sm { height: 34px; padding: 0 14px; }
    .qo-act .btn { border-radius: 8px; font-weight: 600; white-space: nowrap; }
    .qo-decide { flex-direction: column; align-items: stretch; }
    .qo-wait { margin: 0; font-size: 12.5px; color: #5f6f70; }
    .qo-answer[data-turn='yours'] .qo-wait { color: #92400e; font-weight: 600; }
    .qo-readonly { margin-top: 10px; }
    .qo-quote { margin: 0; padding: 8px 10px; border-left: 3px solid #b45309; background: #fff7ed; border-radius: 6px; font-size: 13px; color: #3f3f46; white-space: pre-line; overflow-wrap: anywhere; }
    .qo-btns { display: flex; flex-wrap: wrap; gap: 8px; justify-content: flex-end; }
  `,
})
export class QualityObservationItem implements OnInit {
  protected readonly shownId = baseZedId;
  protected readonly api = inject(QualityApi);
  private readonly system = inject(ASSESSMENT_SYSTEM);
  protected readonly handholding = this.system === 'consultancy';
  protected readonly severityLabel = severityLabel;
  protected readonly stateLabel = stateLabel;
  /** The text of the newest follow-up (the one the agency answers now). */
  protected lastFollowUp(o: QoObservation): string {
    for (let i = o.history.length - 1; i >= 0; i--) if (o.history[i].kind === 'FollowUp') return o.history[i].text ?? '';
    return '';
  }
  protected readonly refText = refText;

  readonly item = input.required<QoObservation>();
  readonly canRespond = input(false);

  /** 2026-12-22: whom a reader waits for: the agency (organisation), or the assessor (consultant) the observation is about. */
  protected waitingHint(o: QoObservation): string {
    if (!aboutAgency(o.about))
      return this.handholding ? t('staff.quality.item.readonly.waitingConsultant.hint', 'Waiting for the consultant to reply.')
        : t('staff.quality.item.readonly.waitingAssessor.hint', 'Waiting for the assessor to reply.');
    return this.handholding ? t('staff.quality.item.readonly.waitingCo.hint', 'Waiting for the organisation to reply.')
      : t('staff.quality.item.readonly.waiting.hint', 'Waiting for the agency to reply.');
  }

  /** The ZED team's hint: replied (close or follow up) or waiting, naming who answers. */
  protected decideHint(o: QoObservation): string {
    const assessor = !aboutAgency(o.about);
    if (o.status === 'Responded') {
      if (assessor)
        return this.handholding ? t('staff.quality.item.decide.repliedConsultant.hint', 'The consultant has replied. Close the observation, or send a follow-up if the reply is not enough.')
          : t('staff.quality.item.decide.repliedAssessor.hint', 'The assessor has replied. Close the observation, or send a follow-up if the reply is not enough.');
      return this.handholding ? t('staff.quality.item.decide.repliedCo.hint', 'The organisation has replied. Close the observation, or send a follow-up if the reply is not enough.')
        : t('staff.quality.item.decide.replied.hint', 'The agency has replied. Close the observation, or send a follow-up if the reply is not enough.');
    }
    if (assessor)
      return this.handholding ? t('staff.quality.item.decide.waitingConsultant.hint', 'Waiting for a reply from the consultant. You can send a follow-up as a reminder, or close it.')
        : t('staff.quality.item.decide.waitingAssessor.hint', 'Waiting for a reply from the assessor. You can send a follow-up as a reminder, or close it.');
    return this.handholding ? t('staff.quality.item.decide.waitingCo.hint', 'Waiting for a reply from the organisation. You can send a follow-up as a reminder, or close it.')
      : t('staff.quality.item.decide.waiting.hint', 'Waiting for a reply from the agency. You can send a follow-up as a reminder, or close it.');
  }
  readonly canClose = input(false);
  /** On the list page: the unit's ZED ID and level. */
  readonly showUnit = input(false);
  /** 2026-12-14: the thread shows open (the side panel); the list page keeps it folded. */
  readonly expanded = input(false);
  /** 2026-12-14: a tick box to close several together (the side panel, the ZED team, open ones). */
  readonly selectable = input(false);
  readonly selected = input(false);
  readonly toggled = output<void>();
  /** After a reply / follow-up / close / reopen: the message (the owner reloads). */
  readonly changed = output<string>();

  protected readonly open = signal(false);
  protected readonly note = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal('');

  ngOnInit(): void {
    if (this.expanded() && this.item().history.length > 1) this.open.set(true);
  }

  /** A step as its line shows it; the follow-ups numbered ("Follow-up 2"). */
  protected stepTitle(o: QoObservation, index: number): string {
    return stepTitle(o, index, this.handholding);
  }

  protected aboutLabel(o: QoObservation): string {
    return (o.about && aboutLabels(this.system)[o.about]) || t('staff.quality.item.aboutAssessment.label', 'the assessment');
  }

  /** "12 h", "under an hour" (0; it read "0 h"), or — when not yet. */
  protected hoursOf(h: number | null | undefined): string {
    if (h == null) return '—';
    return h < 1 ? t('staff.quality.time.underHour.label', 'under an hour') : t('staff.quality.time.hours.label', '{count} h', { count: h });
  }

  protected async act(call: Observable<{ message: string }>): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      const r = await firstValueFrom(call);
      this.note.set('');
      this.changed.emit(r.message);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
