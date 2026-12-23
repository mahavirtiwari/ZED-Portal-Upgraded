import { Component, computed, input, linkedSignal, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TextPipe } from '../../content/page-text';
import type { AppFormSection } from './app-forms';
import { askedAt } from './app-forms-section-card';

/** What the server takes to add (no key) or save a section. */
export interface SectionRequest { key: string | null; label: string; help: string | null; milestone: number | null; after: string | null }

/** 2026-12-23: "Add section" and "Edit section" of the handholding form. A standard section takes a name and a note only. */
@Component({
  selector: 'zed-app-form-section-dialog',
  imports: [FormsModule, TextPipe],
  template: `
    @let s = section();
    <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="sectionTitle">
      <div class="modal-dialog modal-dialog-scrollable sd">
        <div class="modal-content">
          <div class="modal-header">
            <div class="modal-title w-100 d-flex justify-content-between align-items-start gap-3">
              <div>
                <h3 class="registration-title m-0" id="sectionTitle">{{ s ? ('Edit section' | t: 'staff.appForms.sectionDialog.editTitle') : ('Add section' | t: 'staff.appForms.sectionDialog.addTitle') }}</h3>
                <small class="text-muted">{{ formName() }}</small>
              </div>
              <button type="button" class="btn btn-link p-0" [attr.aria-label]="'Close' | t: 'staff.appForms.dialog.closeAria'" (click)="closed.emit()"><img src="Images/svgicons/close.svg" alt="" /></button>
            </div>
          </div>
          <div class="modal-body">
            <div class="fld">
              <label for="sectionName">{{ 'Section name' | t: 'staff.appForms.sectionDialog.name' }}<span class="req">*</span></label>
              <input type="text" class="form-control" id="sectionName" maxlength="200" [ngModel]="label()" (ngModelChange)="label.set($event)" />
              @if (s?.standardLabel && s!.standardLabel !== label()) { <small>{{ 'Standard: {label}' | t: 'staff.appForms.row.standardNote' : { label: s!.standardLabel! } }}</small> }
            </div>
            <div class="fld">
              <label for="sectionNote">{{ 'Note for the consultant (optional)' | t: 'staff.appForms.sectionDialog.note' }}</label>
              <textarea class="form-control" id="sectionNote" rows="2" maxlength="500" [ngModel]="help()" (ngModelChange)="help.set($event)"></textarea>
            </div>
            <div class="fld">
              <span class="lb">{{ 'Asked at' | t: 'staff.appForms.sectionDialog.askedAt' }}</span>
              @if (!s || s.custom) {
                <div class="seg" role="group" [attr.aria-label]="'Asked at' | t: 'staff.appForms.sectionDialog.askedAt'">
                  @for (m of choices; track m) { <button type="button" [class.active]="milestone() === m" [attr.aria-pressed]="milestone() === m" (click)="milestone.set(m)">{{ asked(m) }}</button> }
                </div>
                <small>{{ 'Milestone 2 has no Basic Information in the app.' | t: 'staff.appForms.sectionDialog.milestone2Note' }}</small>
              } @else {
                <small class="m-0">{{ 'Milestones 1 and 3. This cannot be changed for a standard section.' | t: 'staff.appForms.sectionDialog.standardNote' }}</small>
              }
            </div>
            @if (!s) {
              <div class="fld">
                <label for="sectionAfter">{{ 'Place it after' | t: 'staff.appForms.sectionDialog.after' }}</label>
                <select class="form-select" id="sectionAfter" [ngModel]="after()" (ngModelChange)="after.set($event)">
                  <option value="">{{ 'At the top' | t: 'staff.appForms.sectionDialog.atTop' }}</option>
                  @for (x of sections(); track x.key; let i = $index, end = $last) { <option [value]="x.key">{{ i + 1 }}. {{ x.label }}{{ end ? ' ' + ('(last section)' | t: 'staff.appForms.sectionDialog.lastSection') : '' }}</option> }
                </select>
              </div>
            }
            @if (error()) { <div class="alert alert-danger mb-0" role="alert">{{ error() }}</div> }
          </div>
          <div class="modal-footer">
            @if (s?.custom) { <button type="button" class="btn btn-outline-danger me-auto" [disabled]="busy()" (click)="deleted.emit()">{{ 'Delete section' | t: 'staff.appForms.sectionDialog.deleteButton' }}</button> }
            <button type="button" class="btn btn-default" (click)="closed.emit()">{{ 'Cancel' | t: 'staff.appForms.dialog.cancelButton' }}</button>
            <button type="button" class="btn btn-primary" [disabled]="busy() || !label().trim()" (click)="save()">{{ s ? ('Save' | t: 'staff.appForms.dialog.saveButton') : ('Save and add fields' | t: 'staff.appForms.sectionDialog.saveAddButton') }}</button>
          </div>
        </div>
      </div>
    </div>
    <div class="modal-backdrop show"></div>
  `,
  styles: `
    .modal > .modal-dialog.sd { max-width: 620px; width: calc(100% - 32px); margin-left: auto; margin-right: auto; }
    .fld { margin-bottom: 18px; }
    .fld > :is(label, .lb) { display: block; margin-bottom: 6px; font-size: 14px; font-weight: 600; color: var(--zt-ink); }
    .fld small { display: block; margin-top: 5px; color: #5f6f70; font-size: 12.5px; }
    .modal .sd textarea.form-control { height: auto; min-height: 64px; }`,
})
export class AppFormSectionDialog {
  /** null: a new section. */
  readonly section = input<AppFormSection | null>(null);
  readonly sections = input.required<AppFormSection[]>();
  readonly formName = input('');
  readonly error = input('');
  readonly busy = input(false);
  readonly saved = output<SectionRequest>();
  readonly deleted = output<void>();
  readonly closed = output<void>();

  protected readonly choices = [null, 1, 3];
  protected readonly asked = askedAt;
  protected readonly label = linkedSignal(() => this.section()?.label ?? '');
  protected readonly help = linkedSignal(() => this.section()?.help ?? '');
  protected readonly milestone = linkedSignal<number | null>(() => this.section()?.milestone ?? null);
  protected readonly after = linkedSignal(() => this.sections()[this.sections().length - 1]?.key ?? '');
  private readonly key = computed(() => this.section()?.key ?? null);

  protected save(): void {
    this.saved.emit({ key: this.key(), label: this.label().trim(), help: this.help().trim() || null, milestone: this.milestone(), after: this.key() ? null : this.after() });
  }
}
