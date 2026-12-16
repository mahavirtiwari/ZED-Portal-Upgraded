import { Component, inject, input, output } from '@angular/core';
import { TextPipe } from '../../content/page-text';
import { inr } from '../schemes/schemes.api';
import { FormAnswers, FormField, FormItem, FormSection, IncentiveSchemesApi, filesOf } from './incentive-schemes.api';
import { itemHeading } from './scheme-text';

/**
 * The answers of a scheme application, read only (the summary before submission and the submitted application): each section
 * with its items (an "Add more" item headed by its pick), the fields' values, documents as links, and the answers the assessor
 * found not valid marked with the remark.
 */
@Component({
  selector: 'zed-scheme-answers',
  imports: [TextPipe],
  template: `
    @for (s of sections(); track s.key) {
      <div class="sa-head">
        <h4 class="sa-sec">{{ s.title }}</h4>
        @if (editable()) { <button type="button" class="sa-edit" (click)="editSection.emit(s.key)">{{ 'Edit' | t: 'msme.incentiveScheme.answers.editButton' }}</button> }
      </div>
      @for (item of items(s); track $index; let i = $index) {
        <div class="sa-box">
          @if (s.repeating) {
            <p class="sa-item"><span class="sa-num">{{ i + 1 }}</span>{{ heading(s, item).title || ('Item' | t: 'msme.incentiveScheme.answers.item') }}</p>
          }
          <dl class="sa-rows">
            @for (f of s.fields; track f.key) {
              @let r = remark(s.key, i, f.key);
              <div [class.sa-flag]="r !== null">
                <dt>{{ f.label }}</dt>
                <dd>
                  @if (f.type === 'document' || f.type === 'photo') {
                    <span class="sa-files">
                      @for (n of files(item, f); track n) { <a [href]="url(n)" target="_blank" rel="noopener">{{ 'View' | t: 'msme.incentiveScheme.answers.view' }} {{ $index + 1 }}</a> }
                      @empty { <span>—</span> }
                    </span>
                  } @else {
                    {{ show(item, f) }}
                  }
                  @if (r !== null) { <small class="sa-remark">{{ 'Not valid' | t: 'msme.incentiveScheme.field.notValid' }}@if (r) { : {{ r }} }</small> }
                </dd>
              </div>
            }
          </dl>
        </div>
      } @empty {
        <p class="sa-none">{{ 'Nothing added.' | t: 'msme.incentiveScheme.answers.none' }}</p>
      }
    }
  `,
  // 2026-12-16 (FA flow review): label / value rows in a thin-bordered box per item (the bordered tables read as a print-out).
  styles: `
    :host { display: block; }
    .sa-head { display: flex; align-items: center; justify-content: space-between; gap: 12px; margin: 4px 0 10px; }
    .sa-sec { margin: 0; font-size: 12px; font-weight: 800; letter-spacing: .06em; text-transform: uppercase; color: var(--zt-dark); }
    .sa-edit { border: 0; border-radius: 7px; padding: 4px 14px; font-size: 12.5px; font-weight: 700; color: #fff; background: var(--zt-dark); cursor: pointer; }
    .sa-box { margin-bottom: 14px; border: 1px solid #dde7e8; border-radius: 12px; overflow: hidden; }
    .sa-item { display: flex; align-items: center; gap: 10px; margin: 0; padding: 10px 16px; font-size: 14px; font-weight: 700; color: var(--zt-ink);
      background: #f6fafa; border-bottom: 1px solid #dde7e8; overflow-wrap: anywhere; }
    .sa-num { flex: none; width: 24px; height: 24px; border-radius: 50%; display: grid; place-items: center; font-size: 11.5px; font-weight: 800;
      color: var(--zt-dark); background: var(--zt-tint); }
    .sa-rows { margin: 0; }
    .sa-rows > div { display: grid; grid-template-columns: minmax(0, 2fr) minmax(0, 3fr); gap: 4px 16px; padding: 9px 16px; }
    .sa-rows > div + div { border-top: 1px solid #edf2f2; }
    .sa-rows dt { font-size: 13px; font-weight: 600; color: #5f6f70; }
    .sa-rows dd { margin: 0; font-size: 14px; font-weight: 600; color: var(--zt-ink); overflow-wrap: anywhere; }
    .sa-flag { background: #fffaf0; }
    .sa-files { display: inline-flex; flex-wrap: wrap; gap: 8px; }
    .sa-files a { padding: 2px 12px; border-radius: 6px; font-size: 12.5px; font-weight: 700; color: #fff; background: var(--zt-dark); text-decoration: none; }
    .sa-remark { display: block; margin-top: 4px; color: #8a5a00; }
    .sa-none { color: #6f8487; }
    @media (max-width: 575.98px) { .sa-rows > div { grid-template-columns: minmax(0, 1fr); } }
  `,
})
export class SchemeAnswersComponent {
  private readonly api = inject(IncentiveSchemesApi);

  readonly code = input.required<string>();
  readonly sections = input.required<FormSection[]>();
  readonly answers = input.required<FormAnswers>();
  /** The answers found not valid: path → remark. */
  readonly checks = input<{ path: string; remarks: string | null }[]>([]);
  /** 2026-12-16: the review before submission: an "Edit" beside each section (the section's key is emitted). */
  readonly editable = input(false);
  readonly editSection = output<string>();
  protected readonly heading = itemHeading;

  protected items(s: FormSection): FormItem[] {
    return (this.answers().sections[s.key] ?? []).filter((i) => i.saved || !s.repeating);
  }

  protected files(item: FormItem, f: FormField): string[] {
    return filesOf(item.values[f.key]);
  }

  protected url(name: string): string {
    return this.api.fileUrl(this.code(), name);
  }

  protected show(item: FormItem, f: FormField): string {
    const v = item.values[f.key];
    if (v === null || v === undefined || v === '') return '—';
    if (f.type === 'amount') return `₹ ${inr(v)}`;
    if (f.type === 'multichoice') return filesOf(v).join(', ');
    if (f.type === 'date') {
      const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(v);
      return m ? `${m[3]}-${m[2]}-${m[1]}` : v;
    }
    return v;
  }

  protected remark(section: string, item: number, field: string): string | null {
    const c = this.checks().find((x) => x.path === `${section}/${item}/${field}`);
    return c ? c.remarks ?? '' : null;
  }
}
