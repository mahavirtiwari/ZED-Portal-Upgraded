import { ownParameter } from '../remote/co-part';
import { Component, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom, tap } from 'rxjs';
import { ContentTextComponent } from '../../content/content-text';
import { TextPipe, t } from '../../content/page-text';
import { text } from '../assessment/assessment-shared';
import { Checkpoint, CheckpointDialog, CheckpointSaveRequest, checkpointsOf, withSiteApp } from '../assessment/checkpoint-dialog';
import { CheckpointAnswerSave } from '../assessment/cp-answer';
import { ProductBlock } from '../case-overview/product-blocks';
import { ProductDetailsDialog } from '../case-overview/product-details-dialog';
import { SubmitChecklist, allTicked } from '../quality/submit-checklist';
import { isMulti, items, shown } from '../remote/basic-info-rows';
import { BasicField, FinalSubmitCheck, RemoteApi, RemoteDetails, Row, appConformanceNo } from '../remote/remote.api';
import { ToastService } from '../toast';
import { SaNcRound } from './site-review.api';
import { paramNo } from '../../msme/shared/parameter-number';
import { SubmitSummary } from '../edit-guard';
import { SubmitSummaryPanel, submitButtonLabel } from '../submit-summary';

interface Choice { kind: 'conformance' | 'product' | 'siteExterior'; id: number | null; title: string; value: string; remarks: string; max: number; appNo?: boolean }
interface TextEdit { kind: 'basicInfo' | 'ofi' | 'meeting'; id: number | null; column: string; title: string; value: string; yesNo: boolean; field?: BasicField; unit?: string; picked?: string[] }
interface FinalSubmitEdit { check: FinalSubmitCheck; comments: string; confirmed: boolean; ticked: string[] }

/**
 * 2026-12-03 (the product owner: "One page"): the lead site assessor's actions on an onsite case, on the site assessment
 * details page (sa-details) instead of a second page. The page calls these methods from its tabs (meeting remarks, site
 * exterior and product validation, Basic information answers, OFI comments, checkpoint answers, requirement remarks, NC review,
 * final submit); this component holds the pop-ups and sends every change to the site assessment API (api/staff/remote, the
 * same endpoints and server checks as the old site assessment page: lead assessor only, status 13 or an answered NC round, the
 * SA app's evidence locked). After a change it emits <code>changed</code> so the page reloads.
 */
@Component({
  selector: 'zed-sa-assessor',
  imports: [FormsModule, ProductDetailsDialog, CheckpointDialog, SubmitChecklist, ContentTextComponent, TextPipe, SubmitSummaryPanel],
  template: `
    @if (checkpointEdit(); as e) {
      <zed-checkpoint-dialog [title]="e.title" [checkpoints]="e.checkpoints" stage="Site" [busy]="busy()" [error]="modalError()"
        (saved)="saveCheckpoints($event)" (closed)="checkpointEdit.set(null)" />
    }

    @if (productEdit(); as b) {
      <zed-product-details-dialog [block]="b" [target]="{ side: b.sa!, own: true }" [fields]="remote()?.productDetails?.fields ?? []" [busy]="busy()" [error]="modalError()"
        (saved)="saveProductDetails(b, $event)" (closed)="productEdit.set(null)" />
    }

    @if (choice(); as c) {
      <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="saChoiceTitle">
        <div class="modal-dialog">
          <div class="modal-content">
            <form (ngSubmit)="saveChoice()" novalidate>
              <div class="modal-header justify-content-between">
                <h5 class="modal-title" id="saChoiceTitle">{{ c.title }}</h5>
                <button type="button" class="btn-close" [attr.aria-label]="'Close' | t: 'staff.remote.closeAria'" (click)="choice.set(null)"></button>
              </div>
              <div class="modal-body">
                <div class="row mb-3">
                  <span class="col-sm-4">{{ c.kind === 'conformance' ? ('Conformance' | t: 'staff.remote.choice.conformance.label') : ('Verified' | t: 'staff.remote.choice.verified.label') }}</span>
                  <div class="col-sm-8">
                    <label class="radio-label"><input type="radio" class="option-input yes radio" name="choice" value="Yes" [disabled]="!!c.appNo" [(ngModel)]="c.value" /> {{ 'Yes' | t: 'staff.remote.choice.yes.label' }}&nbsp;</label>
                    <label class="radio-label"><input type="radio" class="option-input no radio" name="choice" value="No" [(ngModel)]="c.value" /> {{ 'No' | t: 'staff.remote.choice.no.label' }}</label>
                    @if (c.appNo) { <div class="choice-app-locked" data-app-locked>{{ 'The ZED SA app conformance was No, so it cannot be changed to Yes.' | t: 'staff.remote.choice.appLocked.note' }}</div> }
                  </div>
                </div>
                <div class="row">
                  <label class="col-sm-4" for="saChoiceRemarks">{{ 'Remarks' | t: 'staff.remote.choice.remarks.label' }}</label>
                  <div class="col-sm-8"><textarea id="saChoiceRemarks" name="remarks" class="form-control" [maxLength]="c.max" rows="4" [(ngModel)]="c.remarks"></textarea></div>
                </div>
                @if (modalError()) { <div class="alert alert-danger mt-2" role="alert">{{ modalError() }}</div> }
              </div>
              <div class="modal-footer">
                <input type="button" class="btn btn-default" [value]="'Cancel' | t: 'staff.remote.cancelButton'" (click)="choice.set(null)" />
                <input type="submit" class="btn btn-primary sa-choice-save" [value]="'Submit' | t: 'staff.remote.choice.submitButton'" [disabled]="busy()" />
              </div>
            </form>
          </div>
        </div>
      </div>
      <div class="modal-backdrop show"></div>
    }

    @if (textEdit(); as e) {
      <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="saTextTitle">
        <div class="modal-dialog">
          <div class="modal-content">
            <form (ngSubmit)="saveText()" novalidate>
              <div class="modal-header justify-content-between">
                <h5 class="modal-title" id="saTextTitle">{{ e.title }}</h5>
                <button type="button" class="btn-close" [attr.aria-label]="'Close' | t: 'staff.remote.closeAria'" (click)="textEdit.set(null)"></button>
              </div>
              <div class="modal-body">
                @if (e.kind === 'basicInfo' && e.unit) {
                  <div class="zm-unit-answer"><span>{{ "Unit's answer:" | t: 'staff.remote.text.unitAnswer.label' }} <strong>{{ e.unit }}</strong></span><button type="button" class="btn btn-outline-primary btn-sm use-unit" (click)="useUnitAnswer(e)">{{ "Use unit's answer" | t: 'staff.remote.text.useUnitButton' }}</button></div>
                }
                @if (e.picked) {
                  <div class="zm-checks" role="group" [attr.aria-label]="'Response' | t: 'staff.remote.text.responseAria'">
                    @for (o of e.field?.options ?? []; track o) {
                      <label class="form-check"><input type="checkbox" class="form-check-input" [checked]="e.picked.includes(o)" (change)="togglePick(e, o, $any($event.target).checked)" /> {{ o }}</label>
                    }
                  </div>
                } @else if (e.kind === 'basicInfo' && e.field?.type === 'dropdown') {
                  <select class="form-select" name="textValue" [attr.aria-label]="'Response' | t: 'staff.remote.text.responseAria'" [(ngModel)]="e.value">
                    <option value=""></option>
                    @for (o of answerOptions(e); track o) { <option [value]="o">{{ o }}</option> }
                  </select>
                } @else if (e.kind === 'basicInfo' && (e.field?.type === 'number' || e.field?.type === 'decimal')) {
                  <input class="form-control" name="textValue" type="text" inputmode="decimal" maxlength="20" [attr.aria-label]="'Response' | t: 'staff.remote.text.responseAria'" [(ngModel)]="e.value" />
                } @else if (e.yesNo) {
                  <select class="form-select" name="textValue" [attr.aria-label]="'Response' | t: 'staff.remote.text.responseAria'" [(ngModel)]="e.value">
                    <option value=""></option>
                    <option value="Yes">{{ 'Yes' | t: 'staff.remote.text.yes.label' }}</option>
                    <option value="No">{{ 'No' | t: 'staff.remote.text.no.label' }}</option>
                  </select>
                } @else if (e.kind === 'basicInfo') {
                  <input class="form-control" name="textValue" maxlength="2000" [attr.aria-label]="'Response' | t: 'staff.remote.text.responseAria'" [(ngModel)]="e.value" />
                } @else {
                  <textarea class="form-control" name="textValue" maxlength="2000" rows="4" [attr.aria-label]="'Comments' | t: 'staff.remote.text.commentsAria'" [(ngModel)]="e.value"></textarea>
                }
                @if (modalError()) { <div class="alert alert-danger mt-2" role="alert">{{ modalError() }}</div> }
              </div>
              <div class="modal-footer">
                <input type="button" class="btn btn-default" [value]="'Cancel' | t: 'staff.remote.cancelButton'" (click)="textEdit.set(null)" />
                <input type="submit" class="btn btn-primary sa-text-save" [value]="'Update' | t: 'staff.remote.text.updateButton'" [disabled]="busy()" />
              </div>
            </form>
          </div>
        </div>
      </div>
      <div class="modal-backdrop show"></div>
    }

    @if (finalSubmit(); as f) {
      <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="saFinalTitle">
        <div class="modal-dialog modal-lg">
          <div class="modal-content">
            <div class="modal-header justify-content-between">
              <h5 class="modal-title" id="saFinalTitle">{{ 'Confirm Final Submit' | t: 'staff.remote.finalSubmit.title' }}</h5>
              <button type="button" class="btn-close" [attr.aria-label]="'Close' | t: 'staff.remote.closeAria'" (click)="finalSubmit.set(null)"></button>
            </div>
            <div class="modal-body">
              @if (coOnly()) { <div class="alert alert-info" role="status" data-co-submit>{{ 'You submit your own parameters. The lead assessor then final submits the assessment.' | t: 'staff.coPart.submit.text' }}</div> }
              <zed-submit-summary [summary]="summary()" design="cards" />
              @if (f.check.raisesNc && !summary()) { <div class="alert alert-warning" role="status">{{ 'Non-conformance(s) will be raised for this unit.' | t: 'staff.remote.finalSubmit.ncWarning.text' }}</div> }
              @if (ncProducts().length) {
                <table class="table table-zed zm-fs-table">
                  <thead><tr><th>{{ 'Product Name' | t: 'staff.remote.finalSubmit.column.product' }}</th><th>{{ 'Assessor Remarks' | t: 'staff.remote.finalSubmit.column.remarks' }}</th></tr></thead>
                  <tbody>@for (p of ncProducts(); track $index) { <tr><td>{{ p.name }}</td><td>{{ p.remarks }}</td></tr> }</tbody>
                </table>
              }
              @if (ncRequirements().length) {
                <div class="fw-semibold mb-1 mt-2" data-nc-list-head>{{ 'Requirements that do not conform ({count})' | t: 'staff.editGuard.summary.cards.listTitle' : { count: ncRequirements().length } }}</div>
                <table class="table table-zed zm-fs-table">
                  <thead><tr><th class="zm-no">{{ 'Code' | t: 'staff.remote.finalSubmit.column.code' }}</th><th>{{ 'Requirement' | t: 'staff.remote.finalSubmit.column.requirement' }}</th><th>{{ 'Assessor Remark' | t: 'staff.remote.finalSubmit.column.remark' }}</th></tr></thead>
                  <tbody>
                    @for (r of ncRequirements(); track $index) {
                      <tr><td class="zm-no">{{ paramNo(r) }}.{{ col(r, 'RequirementCode') }}</td><td>{{ col(r, 'RequirementName') }}</td><td>{{ col(r, 'SaAssessorRemarks') }}</td></tr>
                    }
                  </tbody>
                </table>
              }
              <label class="form-label" for="saFinalComments">{{ 'Comments' | t: 'staff.remote.finalSubmit.comments.label' }}<span class="req">*</span></label>
              <textarea id="saFinalComments" name="finalComments" class="form-control" maxlength="2000" rows="4" [(ngModel)]="f.comments"></textarea>
              <!-- 2026-12-16: the declaration and the Admin's checklist as one list of aligned tick rows. -->
              <div class="zed-ticks">
                <label class="zed-tick" for="saFinalConfirm">
                  <input type="checkbox" class="form-check-input" id="saFinalConfirm" name="finalConfirm" [(ngModel)]="f.confirmed" />
                  <zed-text key="staff.assessment.remote.fairConfirm.checkbox" [inline]="true" />
                </label>
                @if (f.check.checklist?.length) { <zed-submit-checklist [items]="f.check.checklist ?? []" [(ticked)]="f.ticked" /> }
              </div>
              @if (modalError()) { <div class="alert alert-danger mt-2" role="alert">{{ modalError() }}</div> }
            </div>
            <div class="modal-footer">
              <input type="button" class="btn btn-default" [value]="'Cancel' | t: 'staff.remote.cancelButton'" (click)="finalSubmit.set(null)" />
              <input type="button" class="btn btn-primary submit" [value]="finalSubmitLabel()" [disabled]="!canSubmit(f) || busy()" (click)="submit()" />
            </div>
          </div>
        </div>
      </div>
      <div class="modal-backdrop show"></div>
    }
  `,
})
export class SaAssessor {
  readonly zedId = input.required<string>();
  readonly certification = input.required<string>();
  /** The site assessment API's view of the case (permissions, NC round, Basic information fields); null: no actions. */
  readonly remote = input<RemoteDetails | null>(null);
  /** The open NC round's rows (from the page's details). */
  readonly ncRound = input<SaNcRound | null>(null);
  /** The checkpoints of the unit's requirement rows (the page's details). */
  readonly checkpoints = input<Checkpoint[]>([]);
  /** 2026-12-04: the confirm step's summary (the page's edit guard, staff/edit-guard.ts); its digest goes with the submit. */
  readonly summary = input<SubmitSummary | null>(null);
  /** 2026-12-14: the final submit button says where the case goes. */
  protected readonly finalSubmitLabel = computed(() => submitButtonLabel(this.summary(), t('staff.remote.finalSubmit.submitButton', 'Submit')));
  /** A change was saved: the page reloads. */
  readonly changed = output<void>();

  private readonly api = inject(RemoteApi);
  private readonly toast = inject(ToastService);
  protected readonly col = text;
  protected readonly paramNo = paramNo;

  readonly busy = signal(false);
  protected readonly modalError = signal('');
  protected readonly choice = signal<Choice | null>(null);
  protected readonly textEdit = signal<TextEdit | null>(null);
  protected readonly checkpointEdit = signal<{ id: number; checkpoints: Checkpoint[]; title: string } | null>(null);
  protected readonly finalSubmit = signal<FinalSubmitEdit | null>(null);
  protected readonly productEdit = signal<ProductBlock | null>(null);

  private readonly msme = computed<Row>(() => this.remote()?.msme ?? {});
  /** Products and requirements marked "No" (the final submit pop-up); in an NC round, the round's. */
  protected readonly ncProducts = computed(() => {
    if (this.coOnly()) return [];
    const round = this.remote()?.nc ? this.ncRound() : null;
    return round
      ? round.products.filter((p) => p.isSaVerified === 'No').map((p) => ({ name: p.productName ?? '', remarks: p.saAssessorRemarks ?? '' }))
      : (this.remote()?.products ?? []).filter((p) => text(p, 'IsSaVerified') === 'No').map((p) => ({ name: text(p, 'ProductName'), remarks: text(p, 'SaAssessorRemarks') }));
  });
  protected readonly ncRequirements = computed(() =>
    (this.remote()?.nc ? (this.ncRound()?.requirements ?? []) : (this.remote()?.requirements ?? [])).filter((r) => text(r, 'SaConformance') === 'No'
      && (!this.coOnly() || ownParameter(false, this.remote()?.coAssessor, text(r, 'SectionCode')))));
  /** 2026-12-29: the co-assessor submits the own part only. */
  protected readonly coOnly = computed(() => this.remote()?.permissions.isLeadAssessor === false);

  private id(v: unknown): number {
    return Number(v);
  }

  /** Runs a change, closes the pop-up and asks the page to reload; errors stay in the pop-up (or a toast when none is open). */
  private async run(call: Observable<unknown>, close: () => void, inModal = true): Promise<boolean> {
    this.busy.set(true);
    this.modalError.set('');
    try {
      await firstValueFrom(call);
      close();
      this.changed.emit();
      return true;
    } catch (err) {
      if (inModal) this.modalError.set(apiErrorMessage(err));
      else this.toast.error(apiErrorMessage(err));
      return false;
    } finally {
      this.busy.set(false);
    }
  }

  // ------------------------------------------------------------------ validations (site exterior, products, requirements)

  /** Valid / not valid with remarks: the site exterior photos (id null) or a product. */
  openValidate(kind: 'product' | 'siteExterior', id: unknown, title: string, value: string | null | undefined, remarks: string | null | undefined): void {
    this.modalError.set('');
    // An empty title takes the default wording (pipes are not allowed in the page's click bindings).
    title ||= kind === 'product' ? t('staff.remote.choice.product.title', 'Product') : t('staff.remote.choice.siteExterior.title', 'Site Exterior Photos');
    this.choice.set({ kind, id: kind === 'product' ? this.id(id) : null, title, value: value ?? '', remarks: remarks ?? '', max: 1000 });
  }

  /** A requirement: its checkpoints in the checkpoint pop-up, else the old Yes / No conformance (NC rounds, rows without checkpoints). */
  openConformance(r: Row): void {
    this.modalError.set('');
    // 2026-12-04: with the ZED SA app's own answers (an app Partial / No cannot be made Yes; the server refuses it too).
    const checkpoints = withSiteApp(checkpointsOf(this.checkpoints(), r['Id']), this.remote()?.checkpoints);
    if (checkpoints.length) {
      this.checkpointEdit.set({ id: this.id(r['Id']), checkpoints, title: `${paramNo(r)}.${text(r, 'RequirementCode')}` });
      return;
    }
    this.choice.set({ kind: 'conformance', id: this.id(r['Id']), title: t('staff.remote.choice.conformance.title', 'Conformance'),
      value: text(r, 'SaConformance'), remarks: text(r, 'SaAssessorRemarks'), max: 2000, appNo: appConformanceNo(r, this.remote()?.requirements) });
  }

  protected async saveCheckpoints(body: CheckpointSaveRequest): Promise<void> {
    const e = this.checkpointEdit();
    if (e) await this.run(this.api.checkpoints(this.zedId(), this.certification(), e.id, body), () => this.checkpointEdit.set(null));
  }

  protected async saveChoice(): Promise<void> {
    const c = this.choice();
    if (!c) return;
    if (c.value !== 'Yes' && c.value !== 'No') {
      this.modalError.set(t('staff.remote.requiredError', 'This is required.'));
      return;
    }
    if (c.value === 'No' && !c.remarks.trim()) {
      this.modalError.set(t('staff.remote.choice.remarksError', 'Please enter remarks.'));
      return;
    }
    if (c.value === 'Yes' && c.appNo) {
      this.modalError.set(t('staff.remote.choice.appLockedError', 'The ZED SA app conformance was No, so it cannot be changed to Yes.'));
      return;
    }
    const [z, l] = [this.zedId(), this.certification()];
    const call = c.kind === 'conformance' ? this.api.conformance(z, l, c.id!, c.value, c.remarks)
      : c.kind === 'product' ? this.api.validateProduct(z, l, c.id!, c.value, c.remarks)
      : this.api.validateSiteExterior(z, l, c.value, c.remarks);
    await this.run(call, () => this.choice.set(null));
  }

  /** One checkpoint answered on its row; the site conformance follows once every checkpoint is answered (the server's rule). */
  answerCheckpoint(requirementId: unknown, checkpointId: number, a: CheckpointAnswerSave): void {
    void this.run(this.api.checkpoint(this.zedId(), this.certification(), this.id(requirementId), checkpointId, a), () => undefined, false);
  }

  /** The site remarks of a requirement, one point per line. */
  saveRemarks(requirementId: unknown, remarks: string): void {
    void this.run(this.api.assessorRemarks(this.zedId(), this.certification(), this.id(requirementId), remarks), () => undefined, false);
  }

  // ------------------------------------------------------------------ texts (Basic information answers, OFI, meeting remarks)

  openBasicInfo(field: BasicField): void {
    if (!field.editable || !field.sa) return;
    this.modalError.set('');
    const value = text(this.msme(), field.sa);
    this.textEdit.set({
      kind: 'basicInfo', id: null, column: field.sa, title: field.label, value, yesNo: field.type === 'yesno', field,
      unit: field.da ? shown(field, text(this.msme(), field.da)) : '', picked: isMulti(field) ? items(value) : undefined,
    });
  }

  /** 2026-12-29: the details the ZED SA app captured of a product, corrected by the lead assessor. */
  openProductDetails(b: ProductBlock): void {
    if (b.sa?.source !== 'sa') return;
    this.modalError.set('');
    this.productEdit.set(b);
  }

  protected saveProductDetails(b: ProductBlock, values: Record<string, string>): void {
    void this.run(this.api.productDetails(this.zedId(), this.certification(), 'sa', b.sa!.id, values), () => this.productEdit.set(null));
  }

  protected answerOptions(e: TextEdit): string[] {
    const options = e.field?.options ?? [];
    return e.value && !options.includes(e.value) && !e.picked ? [...options, e.value] : options;
  }

  protected togglePick(e: TextEdit, option: string, on: boolean): void {
    e.picked = on ? [...(e.picked ?? []), option] : (e.picked ?? []).filter((x) => x !== option);
  }

  protected useUnitAnswer(e: TextEdit): void {
    const unit = e.field?.da ? text(this.msme(), e.field.da) : '';
    e.value = e.picked ? '' : unit;
    if (e.picked) e.picked = items(unit);
  }

  openOfi(sectionId: unknown, comments: string | null | undefined): void {
    this.modalError.set('');
    this.textEdit.set({ kind: 'ofi', id: this.id(sectionId), column: '', title: t('staff.remote.text.ofi.title', 'OFI Comments'), value: comments ?? '', yesNo: false });
  }

  openMeetingComments(meetingId: unknown, comments: string | null | undefined): void {
    this.modalError.set('');
    this.textEdit.set({ kind: 'meeting', id: this.id(meetingId), column: '', title: t('staff.remote.text.meeting.title', 'Meeting Comments'), value: comments ?? '', yesNo: false });
  }

  protected async saveText(): Promise<void> {
    const e = this.textEdit();
    if (!e) return;
    if (e.picked) e.value = e.picked.join(',');
    if (e.field && ['number', 'decimal'].includes(e.field.type) && e.value.trim() && !Number.isFinite(Number(e.value))) {
      this.modalError.set(t('staff.remote.text.numberError', 'Please enter a number.'));
      return;
    }
    if (!e.value.trim()) {
      this.modalError.set(t('staff.remote.requiredError', 'This is required.'));
      return;
    }
    const [z, l] = [this.zedId(), this.certification()];
    const call = e.kind === 'basicInfo' ? this.api.basicInfo(z, l, e.column, e.value)
      : e.kind === 'ofi' ? this.api.ofiComments(z, l, e.id!, e.value)
      : this.api.meetingComments(z, l, e.id!, e.value);
    await this.run(call, () => this.textEdit.set(null));
  }

  // ------------------------------------------------------------------ final submit

  protected canSubmit(f: FinalSubmitEdit): boolean {
    return f.confirmed && allTicked(f.check.checklist ?? [], f.ticked);
  }

  /** Asks the server whether the case can be submitted: opens the pop-up, or returns the refusal's message for the page. */
  async openFinalSubmit(): Promise<string | null> {
    this.busy.set(true);
    try {
      const check = await firstValueFrom(this.api.checkFinalSubmit(this.zedId(), this.certification()));
      if (!check.allowed) {
        const message = check.message ?? t('staff.remote.finalSubmit.incompleteError', 'Please complete the assessment before final submit.');
        this.toast.error(t('staff.remote.finalSubmit.refusedTitle', 'Final submit not possible'), message);
        return message;
      }
      this.modalError.set('');
      this.finalSubmit.set({ check, comments: '', confirmed: false, ticked: [] });
      return null;
    } catch (err) {
      this.toast.error(apiErrorMessage(err));
      return null;
    } finally {
      this.busy.set(false);
    }
  }

  /** 2026-12-29: the co-assessor changes the own submitted part again. */
  async reopenOwnPart(): Promise<void> {
    await this.run(this.api.reopenOwnPart(this.zedId(), this.certification()), () => undefined, false);
  }

  protected async submit(): Promise<void> {
    const f = this.finalSubmit();
    if (!f || !this.canSubmit(f)) return;
    if (!f.comments.trim()) {
      this.modalError.set(t('staff.remote.finalSubmit.commentsError', 'Please enter comments.'));
      return;
    }
    let message = t('staff.remote.finalSubmit.done.message', 'Assessment submitted.');
    // 2026-12-17 (certification test: no message after the NC 5 submit): the outcome is shown as soon as the server answers, before
    // the page reloads (a submitted case may leave this component).
    await this.run(
      this.api.finalSubmit(this.zedId(), this.certification(), f.comments.trim(), f.ticked).pipe(tap((r) => {
        message = r.message || message;
        this.toast.success(message, null, 10000);
      })),
      () => this.finalSubmit.set(null),
    );
  }
}
