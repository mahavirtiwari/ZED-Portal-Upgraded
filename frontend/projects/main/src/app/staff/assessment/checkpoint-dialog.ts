import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, effect, input, output, signal, untracked } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';

/** Who answers: the desktop assessor, the lead site assessor, or the handholding consultant (baseline, progress reviews). */
export type CheckpointStage = 'Desktop' | 'Site' | 'Baseline' | 'Review1' | 'Review2';
export type CheckpointValue = 'Yes' | 'Partial' | 'No';

export interface CheckpointEvidence {
  id: number;
  name: string;
  mandatory: boolean;
  /** The unit sent its file. */
  uploaded: boolean;
  /** The assessor's Yes / No, when validated. */
  verified: string | null;
  /** 2026-12-30 (rule 58): photographed by the site assessor in the ZED SA app; it counts for Yes at the site (the site assessment API only). */
  captured?: boolean;
  /** 2026-12-30 (rule 59): the ids of its pictures (a remote assessment's: "T" and the site tour picture's id). */
  photoIds?: string[] | null;
}

/** 2026-12-30 (rule 59, the user): what a Yes needs at the final stage of a case paid since the rule came in (YesEvidenceRule.Needs). */
export interface YesNeeds {
  /** At least one remark. */
  remark: boolean;
  /** A picture of every mandatory evidence; at least one picture when no evidence is listed (rule 63: optional ones are never needed). */
  picture: boolean;
  /** An NC round: the unit's reply is the evidence. */
  ncRound: boolean;
  /** The pictures the checkpoint has. */
  pictures: number;
}

/** What is still missing of the evidence for a Yes: the evidences without a picture, "any" (one picture), "reply" (the unit's), or nothing. */
export function yesMissing(c: Pick<Checkpoint, 'evidences' | 'yesNeeds'>): { names: string[]; kind: 'names' | 'any' | 'reply' } | null {
  const needs = c.yesNeeds;
  if (!needs?.picture) return null;
  if (needs.ncRound) return needs.pictures ? null : { names: [], kind: 'reply' };
  const names = c.evidences.filter((e) => e.mandatory && !e.captured).map((e) => e.name);
  if (names.length) return { names, kind: 'names' };
  // Rule 63: optional evidences never hold a Yes back; one picture where no evidence is listed at all.
  return needs.pictures || c.evidences.length ? null : { names: [], kind: 'any' };
}

export interface CheckpointAnswer {
  value: CheckpointValue;
  actions: string[];
  remarks: string | null;
}

/** A checkpoint of a unit's requirement row (CheckpointAnswers.Checkpoint, migration 0039). */
export interface Checkpoint {
  /** MsmeOptions.Id. */
  id: number;
  /** MsmeRequirements.Id. */
  requirementId: number;
  optionCode: string;
  text: string;
  /** The Admin's actions needed for No / Partial. */
  actions: string[];
  evidences: CheckpointEvidence[];
  desktop: CheckpointAnswer | null;
  site: CheckpointAnswer | null;
  baseline: CheckpointAnswer | null;
  review1: CheckpointValue | null;
  review2: CheckpointValue | null;
  /** 2026-12-15 (migration 0181): the actionable items (baseline actions) completed at progress review 1 / 2; the milestone page only. */
  review1Done?: string[] | null;
  review2Done?: string[] | null;
  /** 2026-12-04 (migration 0133): the site assessor's own answer in the ZED SA app, on an onsite review (else null). */
  siteApp?: CheckpointValue | null;
  /** 2026-12-30 (rule 59): left out on a case paid before the rule and where another step follows. */
  yesNeeds?: YesNeeds | null;
  /** 2026-12-04 (migration 0135): the consultant's answer in the ZED Consultant app at this handholding stage (else null). */
  consultantApp?: CheckpointValue | null;
}

export interface CheckpointSaveRequest {
  answers: { id: number; answer: CheckpointValue; actions: string[]; remarks: string | null }[];
  remarks: string | null;
}

/** The checkpoints of one requirement row. */
export function checkpointsOf(all: readonly Checkpoint[] | undefined, requirementId: unknown): Checkpoint[] {
  return (all ?? []).filter((c) => String(c.requirementId) === String(requirementId));
}

/** 2026-12-04: the ZED SA app answered Partial / No: the web review cannot make the checkpoint Yes (the server's SiteAppAnswers). */
export function appLocksYes(c: Checkpoint): boolean {
  return c.siteApp === 'Partial' || c.siteApp === 'No';
}

/** The checkpoints with the ZED SA app's answers and photographed evidences of the site assessment API's view of the case (matched by id). */
export function withSiteApp(list: Checkpoint[], from: readonly Checkpoint[] | undefined): Checkpoint[] {
  const app = new Map((from ?? []).filter((c) => c.siteApp).map((c) => [c.id, c.siteApp]));
  const captured = new Set((from ?? []).flatMap((c) => c.evidences ?? []).filter((e) => e.captured).map((e) => e.id));
  return list.map((c) => ({
    ...c,
    ...(app.has(c.id) ? { siteApp: app.get(c.id) } : {}),
    evidences: c.evidences.map((e) => (captured.has(e.id) ? { ...e, captured: true } : e)),
  }));
}

/** The answer given at a stage. */
export function answerAt(c: Checkpoint, stage: CheckpointStage): CheckpointValue | null {
  switch (stage) {
    case 'Desktop': return c.desktop?.value ?? null;
    case 'Site': return c.site?.value ?? null;
    case 'Baseline': return c.baseline?.value ?? null;
    case 'Review1': return c.review1;
    default: return c.review2;
  }
}

interface Edit {
  answer: CheckpointValue | null;
  actions: string[];
  remarks: string;
}

/** The answer chips the pages show beside a checkpoint (class cp-chip, data-v the answer). */
export const CHECKPOINT_CHIP_STYLES = `
  .cp-chip { display: inline-block; font-size: 11px; font-weight: 700; border-radius: 10px; padding: 0 7px; margin-left: 6px; vertical-align: 1px; }
  .cp-chip[data-v='Yes'] { background: #e6f6ec; color: #1e7a3c; }
  .cp-chip[data-v='Partial'] { background: #fff4d6; color: #8a6100; }
  .cp-chip[data-v='No'] { background: #fdeef0; color: #a8303a; }
`;

const VALUES: readonly CheckpointValue[] = ['Yes', 'Partial', 'No'];

/** The shown name of a stage. */
function stageName(stage: CheckpointStage): string {
  switch (stage) {
    case 'Desktop': return t('staff.checkpointDialog.stage.desktopLabel', 'Desktop assessment');
    case 'Site': return t('staff.checkpointDialog.stage.siteLabel', 'Site assessment');
    case 'Baseline': return t('staff.checkpointDialog.stage.baselineLabel', 'Baseline');
    case 'Review1': return t('staff.checkpointDialog.stage.review1Label', 'Progress Review 1');
    default: return t('staff.checkpointDialog.stage.review2Label', 'Progress Review 2');
  }
}

/** The shown word of an answer (the code value stays Yes / Partial / No). */
function valueName(v: CheckpointValue): string {
  return v === 'Yes' ? t('staff.checkpointDialog.answer.yesLabel', 'Yes') : v === 'Partial' ? t('staff.checkpointDialog.answer.partialLabel', 'Partial')
    : t('staff.checkpointDialog.answer.noLabel', 'No');
}

/** "2 Yes" … for the result line. */
function valueCount(v: CheckpointValue, count: number): string {
  return v === 'Yes' ? t('staff.checkpointDialog.result.yesCount', '{count} Yes', { count })
    : v === 'Partial' ? t('staff.checkpointDialog.result.partialCount', '{count} Partial', { count })
      : t('staff.checkpointDialog.result.noCount', '{count} No', { count });
}

/**
 * Yes / Partial / No for each checkpoint of a requirement (desktop assessment, remote / site assessment, handholding):
 * for Yes the checkpoint's evidence, for No / Partial the Admin's actions needed to tick. The requirement is conforming only
 * when every checkpoint is Yes. The same rules are checked again on the server (CheckpointAnswers.Decide).
 */
@Component({
  selector: 'zed-checkpoint-dialog',
  imports: [NgTemplateOutlet, TextPipe],
  template: `
    <ng-template #body>
            @for (c of checkpoints(); track c.id; let i = $index) {
              @let e = edits()[i];
              <section class="cp" [attr.data-checkpoint]="c.optionCode">
                <div class="cp-top">
                  <div class="cp-q"><b>{{ c.optionCode }}.</b> {{ c.text }}</div>
                  <div class="cp-seg" role="radiogroup" [attr.aria-label]="'Answer of checkpoint {code}' | t: 'staff.checkpointDialog.answerAria' : { code: c.optionCode }">
                    @for (v of values; track v) {
                      @let off = v === 'Yes' && locked(c);
                      <label class="cp-opt" [class.on]="e?.answer === v" [class.off]="off" [attr.data-v]="v">
                        <input type="radio" [name]="'cp' + c.id" [value]="v" [checked]="e?.answer === v" [disabled]="off" (change)="set(i, { answer: v })" />{{ valueName(v) }}
                      </label>
                    }
                  </div>
                </div>
                @if (locked(c)) {
                  @if (handholding()) {
                    <div class="cp-lock" data-app-locked>{{ 'Cannot be raised above the answer in the ZED Consultant app ({value}).' | t: 'staff.checkpointDialog.consultantAppLockedNote' : { value: valueName(c.consultantApp!) } }}</div>
                  } @else {
                    <div class="cp-lock" data-app-locked>{{ 'Answered {value} in the ZED SA app, so it cannot be changed to Yes.' | t: 'staff.checkpointDialog.appLockedNote' : { value: valueName(c.siteApp!) } }}</div>
                  }
                }
                @for (p of prior(c); track p.label) {
                  <div class="cp-prior">{{ p.label }}: <span class="cp-chip" [attr.data-v]="p.value">{{ valueName(p.value) }}</span></div>
                }
                @if (c.evidences.length) {
                  <div class="cp-box ev">
                    <h6>{{ handholding() ? ('Evidence to see (for Yes)' | t: 'staff.checkpointDialog.evidence.handholdingHeading') : ('Evidence (for Yes)' | t: 'staff.checkpointDialog.evidence.heading') }}</h6>
                    @for (ev of c.evidences; track ev.id) {
                      <div class="cp-line">
                        <span class="cp-tag" [class.m]="ev.mandatory">{{ ev.mandatory ? ('Mandatory' | t: 'staff.checkpointDialog.evidence.mandatoryLabel') : ('Optional' | t: 'staff.checkpointDialog.evidence.optionalLabel') }}</span>
                        <span>{{ ev.name }}</span>
                        @if (!handholding()) {
                          <span class="cp-state" [class.bad]="!ev.uploaded || ev.verified === 'No'">
                            {{ !ev.uploaded ? ('not uploaded' | t: 'staff.checkpointDialog.evidence.notUploadedLabel') : ev.verified === 'Yes' ? ('verified' | t: 'staff.checkpointDialog.evidence.verifiedLabel')
                              : ev.verified === 'No' ? ('not verified' | t: 'staff.checkpointDialog.evidence.notVerifiedLabel') : ('uploaded' | t: 'staff.checkpointDialog.evidence.uploadedLabel') }}
                          </span>
                        }
                      </div>
                    }
                  </div>
                }
                @if (e && (e.answer === 'No' || e.answer === 'Partial')) {
                  @if (!review()) {
                    <div class="cp-box act">
                      @if (c.actions.length) {
                        <h6>{{ 'Actions needed – tick the ones that apply' | t: 'staff.checkpointDialog.actions.heading' }}</h6>
                        @for (a of c.actions; track a) {
                          <label class="cp-line cp-check">
                            <input type="checkbox" [checked]="e.actions.includes(a)" (change)="toggle(i, a)" /> {{ a }}
                          </label>
                        }
                      }
                      <textarea class="form-control cp-remark" rows="2" maxlength="1000" [attr.aria-label]="'Remark on checkpoint {code}' | t: 'staff.checkpointDialog.remarkAria' : { code: c.optionCode }"
                        [placeholder]="c.actions.length ? ('Remark (optional)' | t: 'staff.checkpointDialog.remark.optionalPlaceholder') : ('What is needed (required)' | t: 'staff.checkpointDialog.remark.requiredPlaceholder')" [value]="e.remarks" (input)="remark(i, $event)"></textarea>
                    </div>
                  }
                }
              </section>
            }
            @if (!handholding()) {
              <div class="cp-result" [class.ok]="conforming()" [hidden]="!allAnswered()">
                {{ 'Requirement result:' | t: 'staff.checkpointDialog.result.label' }} <b>{{ conforming() ? ('Conforming' | t: 'staff.checkpointDialog.result.conformingText') : ('Not conforming' | t: 'staff.checkpointDialog.result.notConformingText') }}</b>
                <small>{{ counts() }}</small>
              </div>
              <label class="cp-label" for="cpRemarks">{{ 'Remarks for the unit' | t: 'staff.checkpointDialog.remarks.label' }}</label>
              <textarea id="cpRemarks" class="form-control" rows="3" maxlength="2000" [value]="remarks()" (input)="remarks.set(value($event))"
                [placeholder]="'Optional. If empty and not conforming, the actions ticked are written as the remarks.' | t: 'staff.checkpointDialog.remarks.placeholder'"></textarea>
            }
            @if (problem() || error()) { <div class="alert alert-danger mt-3 mb-0" role="alert">{{ problem() || error() }}</div> }
    </ng-template>
    @if (inline()) {
      <!-- 2026-11-16 (approved): answered in place on the milestone page, as in the consultant app. -->
      <div class="cp-inline" data-checkpoints-inline>
        <ng-container [ngTemplateOutlet]="body" />
        <div class="cp-inline-actions">
          <input type="button" class="btn btn-primary btn-sm" [attr.value]="'Save Checkpoints' | t: 'staff.checkpointDialog.saveButton'" [disabled]="busy()" (click)="submit()" />
        </div>
      </div>
    } @else {
    <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="cpTitle">
      <div class="modal-dialog modal-lg cp-dialog">
        <div class="modal-content">
          <div class="modal-header justify-content-between">
            <div>
              <h5 class="modal-title" id="cpTitle">{{ 'Checkpoints · {stage}' | t: 'staff.checkpointDialog.title' : { stage: stageTitle() } }}</h5>
              <small class="cp-sub">{{ title() }}</small>
            </div>
            <button type="button" class="btn-close" [attr.aria-label]="'Close' | t: 'staff.checkpointDialog.closeAria'" (click)="closed.emit()"></button>
          </div>
          <div class="modal-body">
            <ng-container [ngTemplateOutlet]="body" />
          </div>
          <div class="modal-footer">
            <input type="button" class="btn btn-default" [attr.value]="'Cancel' | t: 'staff.checkpointDialog.cancelButton'" (click)="closed.emit()" />
            <input type="button" class="btn btn-primary" [attr.value]="'Submit' | t: 'staff.checkpointDialog.submitButton'" [disabled]="busy()" (click)="submit()" />
          </div>
        </div>
      </div>
    </div>
    <div class="modal-backdrop show"></div>
    }
  `,
  styles: `
    .modal > .modal-dialog.cp-dialog { max-width: 860px; width: calc(100% - 32px); }
    .cp-sub { color: #5f6f70; }
    .cp { border-bottom: 1px solid #eef3f3; padding: 12px 0; }
    .cp:first-child { padding-top: 0; }
    .cp-top { display: flex; gap: 14px; justify-content: space-between; align-items: flex-start; flex-wrap: wrap; }
    .cp-q { color: var(--zt-ink); font-weight: 600; flex: 1 1 320px; }
    .cp-seg { display: inline-flex; border: 1.5px solid var(--zt-mid); border-radius: 9px; overflow: hidden; flex: none; }
    .cp-opt { margin: 0; padding: 5px 13px; font-weight: 700; font-size: 13px; color: var(--zt-mid2, #2f7c83); background: #fff; cursor: pointer; border-right: 1.5px solid var(--zt-mid); }
    .cp-opt:last-child { border-right: 0; }
    .cp-opt input { position: absolute; opacity: 0; width: 0; height: 0; }
    .cp-opt:focus-within { outline: 2px solid var(--zt-mid2, #2f7c83); outline-offset: -3px; }
    .cp-opt.on[data-v='Yes'] { background: #2e9e5b; color: #fff; }
    .cp-opt.on[data-v='Partial'] { background: #b88a00; color: #fff; }
    .cp-opt.on[data-v='No'] { background: #a8303a; color: #fff; }
    .cp-opt.off { opacity: .45; cursor: not-allowed; }
    .cp-lock { font-size: 12px; font-weight: 600; color: #8a5200; margin-top: 4px; }
    .cp-prior { font-size: 12px; color: #5f6f70; margin-top: 4px; }
    .cp-chip { font-size: 11.5px; font-weight: 700; border-radius: 10px; padding: 1px 8px; }
    .cp-chip[data-v='Yes'] { background: #e6f6ec; color: #1e7a3c; }
    .cp-chip[data-v='Partial'] { background: #fff4d6; color: #8a6100; }
    .cp-chip[data-v='No'] { background: #fdeef0; color: #a8303a; }
    .cp-box { margin-top: 8px; border-radius: 10px; padding: 8px 10px; font-size: 13px; }
    .cp-box.ev { background: #f6fbf8; border: 1px solid #d4eedd; }
    .cp-box.act { background: #fffaf0; border: 1px solid #f1e0b0; }
    .cp-box h6 { margin: 0 0 5px; font-size: 11.5px; text-transform: uppercase; letter-spacing: .04em; color: #5f6f70; }
    .cp-line { display: flex; align-items: center; gap: 8px; padding: 2px 0; flex-wrap: wrap; }
    .modal .cp-check, .cp-inline .cp-check { font-weight: 400; margin: 0; cursor: pointer; }
    .cp-inline .cp-remark { min-height: 0; height: auto; margin-top: 6px; font-size: 13px; }
    .cp-inline-actions { margin-top: 8px; }
    .cp-tag { font-size: 11px; font-weight: 700; border-radius: 10px; padding: 1px 8px; background: #f2f4f4; color: #5f6f70; }
    .cp-tag.m { background: #f1f0fb; color: #3f3a7a; }
    .cp-state { font-size: 12px; color: #1e7a3c; }
    .cp-state.bad { color: #a8303a; }
    .modal .cp-remark { min-height: 0; height: auto; margin-top: 6px; font-size: 13px; }
    .modal .cp-dialog textarea.form-control { min-height: 0; height: auto; }
    .cp-result { margin: 12px 0; border-radius: 10px; padding: 8px 12px; background: #fdeef0; color: #a8303a; display: flex; gap: 10px; flex-wrap: wrap; align-items: baseline; }
    .cp-result.ok { background: #e6f6ec; color: #1e7a3c; }
    .cp-result small { color: inherit; opacity: .85; }
    .cp-label { display: block; margin-top: 4px; }
  `,
})
export class CheckpointDialog {
  readonly title = input('');
  readonly checkpoints = input.required<Checkpoint[]>();
  readonly stage = input.required<CheckpointStage>();
  readonly busy = input(false);
  /** 2026-11-16: in the page (no pop-up): a SAVE CHECKPOINTS button under the checkpoints, no cancel. */
  readonly inline = input(false);
  /** The server's answer to the last submit. */
  readonly error = input('');
  readonly saved = output<CheckpointSaveRequest>();
  readonly closed = output<void>();

  protected readonly values = VALUES;
  protected readonly valueName = valueName;
  protected readonly edits = signal<Edit[]>([]);
  protected readonly remarks = signal('');
  protected readonly problem = signal('');
  protected readonly stageTitle = computed(() => stageName(this.stage()));
  protected readonly handholding = computed(() => ['Baseline', 'Review1', 'Review2'].includes(this.stage()));
  protected readonly review = computed(() => this.stage() === 'Review1' || this.stage() === 'Review2');
  protected readonly allAnswered = computed(() => this.edits().length > 0 && this.edits().every((e) => e.answer));
  protected readonly conforming = computed(() => this.edits().every((e) => e.answer === 'Yes'));
  protected readonly counts = computed(() =>
    VALUES.map((v) => [v, this.edits().filter((e) => e.answer === v).length] as const).filter(([, n]) => n > 0).map(([v, n]) => valueCount(v, n)).join(' · '));

  constructor() {
    // Each checkpoint starts with the answer already given at this stage.
    effect(() => {
      const stage = this.stage();
      const list = this.checkpoints();
      untracked(() => this.edits.set(list.map((c) => {
        const own = stage === 'Desktop' ? c.desktop : stage === 'Site' ? c.site : stage === 'Baseline' ? c.baseline : null;
        return { answer: answerAt(c, stage), actions: [...(own?.actions ?? [])], remarks: own?.remarks ?? '' };
      })));
    });
  }

  /**
   * 2026-12-04: the site assessment's Yes is closed where the ZED SA app answered Partial / No; the consultant's web Yes is closed
   * where the ZED Consultant app answered Partial / No at this handholding stage (the server's HandholdingAppAnswers).
   */
  protected locked(c: Checkpoint): boolean {
    if (this.handholding()) return c.consultantApp === 'Partial' || c.consultantApp === 'No';
    return this.stage() === 'Site' && appLocksYes(c);
  }

  /** The answers given before this stage, for reference. */
  protected prior(c: Checkpoint): { label: string; value: CheckpointValue }[] {
    const stage = this.stage();
    const list: { label: string; value: CheckpointValue | null | undefined }[] =
      stage === 'Site' ? [{ label: t('staff.checkpointDialog.prior.desktopLabel', 'Desktop assessor'), value: c.desktop?.value },
        { label: t('staff.checkpointDialog.prior.appLabel', 'ZED SA app'), value: c.siteApp }]
        : stage === 'Review1' ? [{ label: stageName('Baseline'), value: c.baseline?.value }]
          : stage === 'Review2' ? [{ label: stageName('Baseline'), value: c.baseline?.value }, { label: stageName('Review1'), value: c.review1 }]
            : [];
    return list.filter((p): p is { label: string; value: CheckpointValue } => !!p.value);
  }

  protected set(i: number, change: Partial<Edit>): void {
    this.problem.set('');
    this.edits.update((list) => list.map((e, j) => (j === i ? { ...e, ...change } : e)));
  }

  protected toggle(i: number, action: string): void {
    const e = this.edits()[i];
    this.set(i, { actions: e.actions.includes(action) ? e.actions.filter((a) => a !== action) : [...e.actions, action] });
  }

  protected remark(i: number, event: Event): void {
    this.set(i, { remarks: this.value(event) });
  }

  protected value(event: Event): string {
    return (event.target as HTMLTextAreaElement).value;
  }

  protected submit(): void {
    const problem = this.check();
    this.problem.set(problem);
    if (problem) return;
    const review = this.review();
    this.saved.emit({
      answers: this.checkpoints().map((c, i) => {
        const e = this.edits()[i];
        const open = e.answer !== 'Yes' && !review;
        return { id: c.id, answer: e.answer!, actions: open ? c.actions.filter((a) => e.actions.includes(a)) : [], remarks: e.remarks.trim() || null };
      }),
      remarks: this.handholding() ? null : this.remarks().trim() || null,
    });
  }

  /** As CheckpointAnswers.Decide, so most mistakes show before saving (the photo rule of handholding is the server's). */
  private check(): string {
    const assessment = !this.handholding();
    for (const [i, c] of this.checkpoints().entries()) {
      const e = this.edits()[i];
      const code = c.optionCode;
      if (!e?.answer) return t('staff.checkpointDialog.chooseError', 'Checkpoint {code}: please choose Yes, Partial or No.', { code });
      if (e.answer === 'Yes' && this.locked(c) && this.handholding())
        return t('staff.checkpointDialog.consultantAppLockedError', 'Checkpoint {code}: answered {value} in the ZED Consultant app, so it cannot be raised to Yes. It can be Partial or No.', { code, value: valueName(c.consultantApp!) });
      if (e.answer === 'Yes' && this.locked(c))
        return t('staff.checkpointDialog.appLockedError', 'Checkpoint {code}: answered {value} in the ZED SA app, so it cannot be changed to Yes.', { code, value: valueName(c.siteApp!) });
      if (e.answer === 'Yes' && assessment) {
        const needed = c.evidences.filter((ev) => ev.mandatory && !(this.stage() === 'Site' && ev.captured));
        const missing = needed.find((ev) => !ev.uploaded);
        if (missing) return t('staff.checkpointDialog.notUploadedError', 'Checkpoint {code}: Yes needs every mandatory evidence; "{evidence}" is not uploaded.', { code, evidence: missing.name });
        const refused = needed.find((ev) => ev.verified === 'No');
        if (refused) return t('staff.checkpointDialog.notVerifiedError', 'Checkpoint {code}: Yes needs every mandatory evidence; "{evidence}" was not verified.', { code, evidence: refused.name });
      }
      if (e.answer !== 'Yes' && !this.review()) {
        if (c.actions.length && !c.actions.some((a) => e.actions.includes(a))) return t('staff.checkpointDialog.actionsError', 'Checkpoint {code}: please tick the actions needed.', { code });
        if (!c.actions.length && !e.remarks.trim()) return t('staff.checkpointDialog.remarksError', 'Checkpoint {code}: please write what is needed.', { code });
      }
    }
    return '';
  }
}
