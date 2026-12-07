import { Component, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TextPipe, t } from '../../content/page-text';
import { CheckpointValue } from './checkpoint-dialog';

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
      } @else {
        <div class="cpa-box" data-remark-box>
          <span class="cpa-box-title">{{ 'What is needed' | t: 'staff.cpAnswer.remarkTitle' }}</span>
          @if (editable()) {
            <textarea [ngModel]="remarkText()" (ngModelChange)="editRemark($event)" maxlength="1000" [attr.aria-label]="'What is needed' | t: 'staff.cpAnswer.remarkTitle'"></textarea>
            <div class="brm-bar"><button type="button" class="btn btn-primary btn-sm" data-save-remark [disabled]="busy() || !remarkText().trim() || (!draft() && remarkText() === (remarks() ?? ''))" (click)="saveRemark()">{{ 'Save' | t: 'staff.cpAnswer.saveButton' }}</button></div>
          } @else { <span>{{ remarks() || '—' }}</span> }
        </div>
      }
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
  readonly save = output<CheckpointAnswerSave>();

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
  /** The remark shown: the one being written, else the stored one. */
  protected readonly remarkText = computed(() => (this.draft() ? this.remark() : this.remarks() ?? ''));
  protected readonly shown = computed(() => this.draft() ?? this.value());
  protected readonly ticked = computed(() => this.draftTicked() ?? (this.value() === 'Yes' ? [] : this.stored()));
  /**
   * 2026-12-07 (ZEDM000037 Bronze: Partial shown with nothing ticked): actions ticked before the Admin changed the checkpoint's
   * list are shown, ticked and fixed, under the list. Only actions of the current list are sent (the server accepts no others).
   */
  protected readonly retired = computed(() => this.ticked().filter((a) => !this.actions().includes(a)));
  protected readonly valid = computed(() => this.ticked().filter((a) => this.actions().includes(a)));

  protected label(v: CheckpointValue): string {
    return answerLabel(v);
  }

  protected pick(v: CheckpointValue): void {
    if (v === 'Yes' && this.yesLocked()) return;
    if (v === 'Yes') {
      this.draft.set(null);
      this.draftTicked.set(null);
      if (this.value() !== 'Yes') this.save.emit({ answer: 'Yes', actions: [], remarks: null });
      return;
    }
    if (v === this.value() && !this.draft()) return;
    // Partial ⇄ No keeps the ticked actions (or the remark) and saves at once; from Yes or nothing, the actions are asked first.
    const keep = this.value() && this.value() !== 'Yes' ? this.stored() : [];
    const send = keep.filter((x) => this.actions().includes(x));
    this.draft.set(v);
    this.draftTicked.set(keep);
    this.remark.set(this.value() && this.value() !== 'Yes' ? this.remarks() ?? '' : '');
    if (this.actions().length ? send.length : !!this.remarks() && this.value() !== 'Yes' && !!this.value()) this.emit(v, send, this.remarks());
  }

  protected toggle(a: string): void {
    const list = this.ticked().includes(a) ? this.ticked().filter((x) => x !== a) : [...this.ticked(), a];
    this.draftTicked.set(list);
    const answer = this.shown();
    const send = list.filter((x) => this.actions().includes(x));
    if (send.length && answer && answer !== 'Yes') this.emit(answer, send, null);
  }

  protected editRemark(text: string): void {
    if (!this.draft()) this.draft.set(this.shown());
    this.remark.set(text);
  }

  protected saveRemark(): void {
    const answer = this.shown();
    if (answer && answer !== 'Yes' && this.remarkText().trim()) this.emit(answer, [], this.remarkText().trim());
  }

  private emit(answer: CheckpointValue, actions: string[], remarks: string | null): void {
    this.save.emit({ answer, actions, remarks });
    // The page reloads after the save; until then the choice stays shown.
  }
}
