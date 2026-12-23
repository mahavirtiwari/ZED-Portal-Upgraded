import { Component, computed, input, model } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { figureLabel } from '../../case-study/case-study-labels';
import { TextPipe } from '../../content/page-text';
import { askedAt } from './app-forms-section-card';

/** When a field of the handholding form is asked, and what the case study does with it. */
export interface FieldUse { milestone: number | null; caseStudy: '' | 'saving' | 'compare'; better: 'lower' | 'higher'; figure: string }

/** 2026-12-23 (approved design): the two new choices of the field pop-up, "Asked at" and "In the case study". */
@Component({
  selector: 'zed-app-form-case-study',
  imports: [FormsModule, TextPipe],
  template: `
    @let u = use();
    <div class="fld">
      <span class="lb">{{ 'Asked at' | t: 'staff.appForms.sectionDialog.askedAt' }}</span>
      @if (only()) {
        <small class="m-0" data-asked-fixed>{{ '{milestone}, as its section.' | t: 'staff.appForms.dialog.askedAt.sectionNote' : { milestone: asked(only()) } }}</small>
      } @else {
        <div class="seg" role="group" [attr.aria-label]="'Asked at' | t: 'staff.appForms.sectionDialog.askedAt'">
          @for (m of choices; track m) { <button type="button" [class.active]="u.milestone === m" [attr.aria-pressed]="u.milestone === m" (click)="ask(m)">{{ asked(m) }}</button> }
        </div>
        <small>{{ 'You can also add a Milestone 3 field to a section you already have, such as Energy Management.' | t: 'staff.appForms.dialog.askedAt.note' }}</small>
      }
    </div>
    <div class="fld">
      <span class="lb">{{ 'In the case study' | t: 'staff.appForms.dialog.caseStudy.label' }}</span>
      <div class="opt" role="radiogroup" [attr.aria-label]="'In the case study' | t: 'staff.appForms.dialog.caseStudy.label'">
        <label><input type="radio" name="caseStudy" value="" [ngModel]="u.caseStudy" (ngModelChange)="show($event)" />
          <span><b>{{ 'Do not show' | t: 'staff.appForms.dialog.caseStudy.none' }}</b><small>{{ 'It stays on the milestone page and in the milestone report.' | t: 'staff.appForms.dialog.caseStudy.noneNote' }}</small></span></label>
        <label [class.na]="!canSave()"><input type="radio" name="caseStudy" value="saving" [disabled]="!canSave()" [ngModel]="u.caseStudy" (ngModelChange)="show($event)" />
          <span><b>{{ 'As a saving, in rupees a year' | t: 'staff.appForms.dialog.caseStudy.saving' }}</b><small>{{ 'It goes on the Savings analysis page and is added to the total.' | t: 'staff.appForms.dialog.caseStudy.savingNote' }}</small></span></label>
        <label [class.na]="!canCompare()"><input type="radio" name="caseStudy" value="compare" [disabled]="!canCompare()" [ngModel]="u.caseStudy" (ngModelChange)="show($event)" />
          <span><b>{{ 'Before and after' | t: 'staff.appForms.dialog.caseStudy.compare' }}</b><small>{{ 'For a field asked at both milestones. You also choose if lower or higher is better.' | t: 'staff.appForms.dialog.caseStudy.compareNote' }}</small></span></label>
      </div>
      @if (!number()) { <small>{{ 'Only a number can be shown in the case study. Choose the type Whole number or Number with decimals.' | t: 'staff.appForms.dialog.caseStudy.numberNote' }}</small> }
    </div>
    @if (u.caseStudy === 'compare') {
      <div class="fld">
        <span class="lb">{{ 'Which is better?' | t: 'staff.appForms.dialog.caseStudy.betterLabel' }}</span>
        <div class="seg" role="group" [attr.aria-label]="'Which is better?' | t: 'staff.appForms.dialog.caseStudy.betterLabel'">
          <button type="button" [class.active]="u.better === 'lower'" [attr.aria-pressed]="u.better === 'lower'" (click)="use.set({ milestone: u.milestone, caseStudy: u.caseStudy, better: 'lower', figure: u.figure })">{{ 'Lower is better' | t: 'staff.appForms.dialog.caseStudy.lower' }}</button>
          <button type="button" [class.active]="u.better === 'higher'" [attr.aria-pressed]="u.better === 'higher'" (click)="use.set({ milestone: u.milestone, caseStudy: u.caseStudy, better: 'higher', figure: u.figure })">{{ 'Higher is better' | t: 'staff.appForms.dialog.caseStudy.higher' }}</button>
        </div>
      </div>
    }
    @if (u.caseStudy === 'saving') {
      <div class="fld">
        <label for="caseStudyFigure">{{ 'Show this figure behind the saving (optional)' | t: 'staff.appForms.dialog.caseStudy.figureLabel' }}</label>
        <select class="form-select" id="caseStudyFigure" [ngModel]="u.figure" (ngModelChange)="use.set({ milestone: u.milestone, caseStudy: u.caseStudy, better: u.better, figure: $event })">
          <option value="">{{ 'None' | t: 'staff.appForms.dialog.caseStudy.figureNone' }}</option>
          @for (f of figures(); track f) { <option [value]="f">{{ '{figure}, before and after' | t: 'staff.appForms.dialog.caseStudy.figureOption' : { figure: name(f) } }}</option> }
        </select>
        <small>{{ 'The case study then explains where the saving came from.' | t: 'staff.appForms.dialog.caseStudy.figureNote' }}</small>
      </div>
    }
  `,
  styles: `
    .fld + .fld { margin-top: 16px; }
    .fld > :is(label, .lb) { display: block; margin-bottom: 6px; font-size: 14px; font-weight: 600; color: #3b4b4c; }
    small { display: block; margin-top: 5px; color: #5f6f70; font-size: 12.5px; }
    .opt { display: grid; gap: 8px; }
    .opt label { display: flex; gap: 11px; margin: 0; padding: 10px 14px; border: 1px solid #c3d2d4; border-radius: 10px; font-weight: 400; cursor: pointer; }
    .opt label:has(input:checked) { border-color: var(--zt-mid); background: var(--zt-tint-2); box-shadow: inset 0 0 0 1px var(--zt-mid); }
    .opt label.na { cursor: default; opacity: .6; }
    .opt input { flex: none; width: 17px; height: 17px; margin: 3px 0 0; accent-color: var(--zt-mid); }
    .opt b { display: block; font-size: 14px; font-weight: 600; color: var(--zt-ink); }
    .opt small { margin: 0; }`,
})
export class AppFormCaseStudy {
  readonly use = model.required<FieldUse>();
  readonly type = input.required<string>();
  /** The milestone of the field's section, when that has one. */
  readonly only = input<number | null>(null);
  readonly figures = input<string[]>([]);

  protected readonly choices = [null, 1, 3];
  protected readonly asked = askedAt;
  protected readonly name = figureLabel;
  protected readonly number = computed(() => ['number', 'decimal'].includes(this.type()));
  protected readonly canSave = computed(() => this.number() && this.only() !== 1);
  protected readonly canCompare = computed(() => this.number() && !this.only());

  /** A field asked at one milestone has no before and after; one asked at Milestone 1 only is no saving. */
  protected ask(milestone: number | null): void {
    const u = this.use();
    const keep = u.caseStudy === 'compare' ? milestone === null : u.caseStudy === 'saving' ? milestone !== 1 : true;
    this.use.set({ ...u, milestone, caseStudy: keep ? u.caseStudy : '' });
  }

  /** A saving is asked at Milestone 3, before and after at both. */
  protected show(caseStudy: FieldUse['caseStudy']): void {
    const u = this.use();
    this.use.set({ ...u, caseStudy, milestone: caseStudy === 'saving' ? 3 : caseStudy === 'compare' ? null : u.milestone });
  }
}
