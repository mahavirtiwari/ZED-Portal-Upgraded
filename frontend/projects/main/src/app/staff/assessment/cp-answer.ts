import { Component, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TextPipe, t } from '../../content/page-text';
import { bulletText, nextPoint, pointsText, remarkPoints } from './bullet-remarks';
import { CheckpointValue, YesNeeds, yesMissing } from './checkpoint-dialog';

/** What a checkpoint's row saves (the server checks it as the dialog's save: CheckpointAnswers.Check). */
export interface CheckpointAnswerSave {
  answer: CheckpointValue;
  actions: string[];
  remarks: string | null;
}

/** Yes / Partial / No as the page shows them (the codes stay Yes / Partial / No). */
export function answerLabel(v: CheckpointValue): string {
  return v === 'Yes' ? t('staff.cpAnswer.yes', 'Yes') : v === 'Partial' ? t('staff.cpAnswer.partial', 'Partial') : t('staff.cpAnswer.no', 'No');
}

/**
 * 2026-12-02 (the user: "keep it check point wise. if all are yes requirement will automatically conform"): a checkpoint answered
 * on its own row. A segmented Yes | Partial | No on the right ("Not answered" before it until answered); for Partial or No the
 * Admin's "Actions needed" open under the checkpoint to tick (at least one), or a remark when the Admin gave none, as the
 * dialog asked. A Yes is saved at once; a Partial / No once its actions are ticked (or its remark written). Read-only: the
 * answer as a chip and the actions as given. The host is display: contents: the control and the box sit in the row's grid.
 * 2026-12-04 (the product owner: "In case if partial or no selected he can not make it yes"): with <code>app</code>, the site
 * assessor's own answer in the ZED SA app, an app Partial / No keeps Yes disabled with the reason under the checkpoint (the
 * server refuses it too: SiteAppAnswers); an app Yes can be lowered and raised back.
 */
@Component({
  selector: 'zed-cp-answer',
  imports: [FormsModule, TextPipe],
  template: `
    <div class="cpa-ctl">
      @if (!shown()) { <span class="cpa-none" data-not-answered>{{ 'Not answered' | t: 'staff.cpAnswer.notAnswered' }}</span> }
      @if (editable()) {
        <div class="cpa-seg" role="radiogroup" [attr.aria-label]="'Answer' | t: 'staff.cpAnswer.aria'">
          @for (v of values; track v) {
            <button type="button" role="radio" class="cpa-opt" [class]="'cpa-opt cpa-' + v.toLowerCase()" [class.on]="shown() === v" [attr.aria-checked]="shown() === v"
              [attr.data-answer]="v" [disabled]="busy() || (v === 'Yes' && yesLocked())" [attr.title]="v === 'Yes' && yesLocked() ? lockText() : null"
              (click)="pick(v)">{{ label(v) }}</button>
          }
        </div>
      } @else if (value(); as v) {
        <span class="cpa-chip" [class]="'cpa-chip cpa-' + v.toLowerCase()" data-answer-chip>{{ label(v) }}</span>
      }
    </div>
    @if (editable() && yesLocked()) { <span class="cpa-lock" data-app-locked>{{ lockText() }}</span> }
    @if (shown() === 'Partial' || shown() === 'No') {
      @if (actions().length) {
        <div class="cpa-box" data-actions-box>
          @if (editable()) {
            <span class="cpa-box-title">{{ 'Actions needed · tick at least one' | t: 'staff.cpAnswer.actionsTitle' }}</span>
            <ul class="cpa-acts">
              @for (a of actions(); track a) {
                <li><label><input type="checkbox" [checked]="ticked().includes(a)" [disabled]="busy()" (change)="toggle(a)" /> {{ a }}</label></li>
              }
              @for (a of retired(); track a) {
                <li class="cpa-retired" data-retired-action><label><input type="checkbox" checked disabled /> {{ a }}</label>
                  <small>{{ 'Ticked earlier; no longer in the actions list' | t: 'staff.cpAnswer.retiredAction' }}</small></li>
              }
            </ul>
            @if (!valid().length) { <span class="cpa-err">{{ 'Tick at least one action to save this answer.' | t: 'staff.cpAnswer.actionsNeeded' }}</span> }
          } @else {
            <!-- 2026-12-03 (assessor UI check): read only, the ticked action items as a list (was the "tick at least one" prompt with greyed boxes). -->
            <span class="cpa-box-title">{{ 'Action items' | t: 'staff.cpAnswer.actionsReadTitle' }}</span>
            <ul class="cpa-read-acts" data-action-items>
              @for (a of ticked(); track a) { <li>{{ a }}</li> } @empty { <li>—</li> }
            </ul>
          }
        </div>
      }
    }
    @if (shown()) {
      <div class="cpa-box" data-remark-box>
        <span class="cpa-box-title">{{ bullets() && shown() === 'Yes' ? ('Remarks *' | t: 'staff.cpAnswer.remarkMust') : remarkRequired() ? ('What is needed' | t: 'staff.cpAnswer.remarkTitle') : ('Remarks (optional)' | t: 'staff.cpAnswer.remarkOptional') }}</span>
        @if (editable()) {
          @if (yesNote(); as n) { <span class="cpa-err" data-yes-note>{{ n[0] }}<b>{{ n[1] }}</b>{{ n[2] }}</span> }
          <textarea [ngModel]="remarkText()" (ngModelChange)="editRemark($event)" (keydown.enter)="enter($event)" [attr.maxlength]="maxTyped()" [attr.aria-label]="'Remarks' | t: 'staff.cpAnswer.remarkAria'"></textarea>
          <div class="brm-bar"><button type="button" class="btn btn-primary btn-sm" data-save-remark [disabled]="!canSaveRemark()" (click)="saveRemark()">{{ 'Save' | t: 'staff.cpAnswer.saveButton' }}</button></div>
        } @else if (points().length > 1) { <ul class="cpa-read-acts">@for (p of points(); track $index) { <li>{{ p }}</li> }</ul>
        } @else { <span>{{ points()[0] || '—' }}</span> }
      </div>
    }
  `,
})
export class CheckpointAnswerRow {
  /** The stored answer. */
  readonly value = input<CheckpointValue | null>(null);
  /** The Admin's actions needed of the checkpoint. */
  readonly actions = input<string[]>([]);
  /** The actions ticked with the stored answer. */
  readonly stored = input<string[]>([]);
  readonly remarks = input<string | null>(null);
  readonly editable = input(false);
  readonly busy = input(false);
  /** 2026-12-04: the site assessor's own answer in the ZED SA app (onsite review); Partial / No keeps Yes disabled. */
  readonly app = input<CheckpointValue | null>(null);
  /**
   * 2026-12-30 (rule 59, approved design): what a Yes needs, and the checkpoint's evidences to say what is missing. With it the
   * remarks are points ("•"), a Yes is saved with Save once its pictures and a remark are there (never at the click).
   */
  readonly needs = input<YesNeeds | null | undefined>(null);
  readonly evidences = input<{ id: number; name: string; mandatory: boolean; uploaded: boolean; verified: string | null; captured?: boolean }[]>([]);
  readonly save = output<CheckpointAnswerSave>();

  protected readonly bullets = computed(() => !!this.needs()?.remark);
  protected readonly points = computed(() => remarkPoints(this.remarks()));
  protected readonly maxTyped = computed(() => (this.bullets() ? 1200 : 1000));
  private readonly missing = computed(() => yesMissing({ evidences: this.evidences(), yesNeeds: this.needs() }));
  /** The remark as it is saved: points one per line under the rule, else the text. */
  protected readonly remarkValue = computed(() => (this.bullets() ? remarkPoints(this.remarkText()).join('\n') : this.remarkText().trim()));
  private readonly tooLong = computed(() => this.bullets() && (this.remarkValue().length > 1000 || remarkPoints(this.remarkText()).some((p) => p.length > 500)));
  /** "To save Yes: add a picture for Safety policy and write at least one remark.": the text before, the names, the text after. */
  protected readonly yesNote = computed<[string, string, string] | null>(() => {
    if (this.shown() !== 'Yes' || !this.bullets()) return null;
    const m = this.missing();
    const remark = !this.remarkValue();
    if (!m) return remark ? [t('staff.cpAnswer.yesNote.remark', 'To save Yes: write at least one remark.'), '', '']
      : this.tooLong() ? [t('staff.cpAnswer.yesNote.long', 'One remark can be up to 500 characters, all together 1000.'), '', ''] : null;
    if (m.kind === 'reply') return [t('staff.cpAnswer.yesNote.reply', 'Yes needs the evidence of the unit for this NC; it has not sent any.'), '', ''];
    if (m.kind === 'any') return [remark ? t('staff.cpAnswer.yesNote.anyRemark', 'To save Yes: add at least one picture and write at least one remark.')
      : t('staff.cpAnswer.yesNote.any', 'To save Yes: add at least one picture.'), '', ''];
    const [before, after = ''] = (remark ? t('staff.cpAnswer.yesNote.namesRemark', 'To save Yes: add a picture for {names} and write at least one remark.')
      : t('staff.cpAnswer.yesNote.names', 'To save Yes: add a picture for {names}.')).split('{names}');
    return [before, m.names.join(', '), after];
  });

  protected readonly yesLocked = computed(() => this.app() === 'Partial' || this.app() === 'No');
  protected readonly lockText = computed(() => {
    const app = this.app();
    return app ? t('staff.cpAnswer.appLocked', 'ZED SA app answer: {value}. It cannot be changed to Yes here.', { value: answerLabel(app) }) : '';
  });

  protected readonly values: CheckpointValue[] = ['Yes', 'Partial', 'No'];
  /** Partial / No chosen but not saved yet (its actions are still to tick). */
  protected readonly draft = signal<CheckpointValue | null>(null);
  private readonly draftTicked = signal<string[] | null>(null);
  protected readonly remark = signal('');
  /** 2026-12-15 (the user: "I want to add remarks. But not able to do so as assessor"): the remark being typed, with any answer. */
  private readonly remarkEdit = signal<string | null>(null);
  /** The remark shown: the one being typed, else the draft's, else the stored one. */
  protected readonly remarkText = computed(() => this.remarkEdit() ?? (this.bullets() ? pointsText(this.draft() && this.draft() !== 'Yes' ? this.remark() : this.remarks()) : this.draft() ? this.remark() : this.remarks() ?? ''));
  /** The remark is the answer itself (Partial / No when the Admin gave no actions); else it is optional. */
  protected readonly remarkRequired = computed(() => (this.shown() === 'Partial' || this.shown() === 'No') && !this.actions().length);
  /**
   * Save remarks: a changed remark, with the answer as it stands (Yes, or Partial / No with its ticked actions). A Partial / No
   * whose actions are not ticked yet waits for them; one without actions needs the remark.
   */
  protected readonly canSaveRemark = computed(() => {
    const answer = this.shown();
    if (!answer || this.busy()) return false;
    const text = this.remarkValue();
    if (this.tooLong() || (answer === 'Yes' && this.bullets() && (!text || !!this.missing()))) return false;
    if (answer !== 'Yes' && (this.actions().length ? !this.valid().length : !text)) return false;
    return !!this.draft() || text !== this.storedRemark();
  });
  /** The remark kept with a new answer or ticks (the one typed, else the stored one). */
  private keptRemark(): string | null {
    return (this.bullets() ? this.remarkValue() : (this.remarkEdit() ?? this.remarks() ?? '').trim()) || null;
  }
  private storedRemark(): string {
    return this.bullets() ? this.points().join('\n') : (this.remarks() ?? '').trim();
  }
  protected readonly shown = computed(() => this.draft() ?? this.value());
  protected readonly ticked = computed(() => this.draftTicked() ?? (this.value() === 'Yes' ? [] : this.stored()));
  /**
   * 2026-12-07 (ZEDM000037 Bronze: Partial shown with nothing ticked): actions ticked before the Admin changed the checkpoint's
   * list are shown, ticked and fixed, under the list. Only actions of the current list are sent (the server accepts no others).
   */
  protected readonly retired = computed(() => this.ticked().filter((a) => !this.actions().includes(a)));
  protected readonly valid = computed(() => this.ticked().filter((a) => this.actions().includes(a)));
  /**
   * 2026-12-19 (approved assessor pages design: "Saved" / "Not saved" on the part's bar): a choice, ticks or remark that differ
   * from the stored answer (a Partial / No whose actions are still to tick, a remark typed but not saved).
   */
  protected readonly dirty = computed(() => {
    const d = this.draft();
    if (d && d !== this.value()) return true;
    if (d && d !== 'Yes') {
      const was = this.stored().filter((a) => this.actions().includes(a));
      const now = this.valid();
      if (was.length !== now.length || now.some((a) => !was.includes(a))) return true;
    }
    const r = this.remarkEdit();
    return r !== null && this.remarkValue() !== this.storedRemark();
  });

  protected label(v: CheckpointValue): string {
    return answerLabel(v);
  }

  protected pick(v: CheckpointValue): void {
    if (v === 'Yes' && this.yesLocked()) return;
    if (v === 'Yes' && this.bullets()) {
      this.draft.set(this.value() === 'Yes' ? null : 'Yes');
      this.draftTicked.set(null);
      return;
    }
    if (v === 'Yes') {
      this.draft.set(null);
      this.draftTicked.set(null);
      if (this.value() !== 'Yes') this.save.emit({ answer: 'Yes', actions: [], remarks: this.keptRemark() });
      return;
    }
    if (v === this.value() && !this.draft()) return;
    // Partial ⇄ No keeps the ticked actions (or the remark) and saves at once; from Yes or nothing, the actions are asked first.
    const keep = this.value() && this.value() !== 'Yes' ? this.stored() : [];
    const send = keep.filter((x) => this.actions().includes(x));
    this.draft.set(v);
    this.draftTicked.set(keep);
    this.remark.set(this.value() && this.value() !== 'Yes' ? this.remarks() ?? '' : '');
    if (this.actions().length ? send.length : !!this.keptRemark() && this.value() !== 'Yes' && !!this.value()) this.emit(v, send, this.keptRemark());
  }

  protected toggle(a: string): void {
    const list = this.ticked().includes(a) ? this.ticked().filter((x) => x !== a) : [...this.ticked(), a];
    this.draftTicked.set(list);
    const answer = this.shown();
    const send = list.filter((x) => this.actions().includes(x));
    if (send.length && answer && answer !== 'Yes') this.emit(answer, send, this.keptRemark());
  }

  protected editRemark(text: string): void {
    this.remarkEdit.set(this.bullets() && text ? bulletText(text) : text);
  }

  /** Enter starts the next point where the remarks are points. */
  protected enter(e: Event): void {
    if (!this.bullets() || (e as KeyboardEvent).isComposing) return;
    this.remarkEdit.set(bulletText(nextPoint(e)));
  }

  protected saveRemark(): void {
    const answer = this.shown();
    if (!answer || !this.canSaveRemark()) return;
    this.emit(answer, answer === 'Yes' ? [] : this.valid(), this.remarkValue() || null);
  }

  private emit(answer: CheckpointValue, actions: string[], remarks: string | null): void {
    this.save.emit({ answer, actions, remarks });
    // The page reloads after the save; until then the choice stays shown.
  }
}
