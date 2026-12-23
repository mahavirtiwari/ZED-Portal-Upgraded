import { Component, OnInit, computed, input, model, signal } from '@angular/core';
import { TextPipe } from '../../content/page-text';
import type { GstState } from './payment.api';
import { TaxAnswers, YesNo, gstinEntryError, tanEntryError } from './tax-check';

/**
 * 2026-12-23 (the user's approved "Fee & tax details" design): the tax questions of the certification, surveillance and handholding
 * payments. The GSTIN box, and the TDS rate with the TAN box, are shown only after Yes. A wrong number is told under its own box while
 * it is typed (tax-check.ts), an unfinished one on leaving the box; the pay button only marks what was not answered at all.
 */
@Component({
  selector: 'zed-tax-details',
  imports: [TextPipe],
  host: { class: 'd-block' },
  template: `
    <section class="pst-card" aria-labelledby="taxTitle">
      <header class="pst-head"><span class="pst-ico" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M6 3h12v18l-3-2-3 2-3-2-3 2zM9 8h6M9 12h6" /></svg></span><h3 id="taxTitle">{{ 'Tax details' | t: 'msme.payment.tax.title' }}</h3></header>

      <div class="pst-q">
        <div>
          <p class="pst-qlabel" id="gstinLabel">{{ 'Is this unit registered under GST?' | t: 'msme.payment.gstin.questionLabel' }}</p>
          <p class="pst-help">{{ 'If yes, your GSTIN is printed on the tax invoice.' | t: 'msme.payment.gstin.help' }}</p>
        </div>
        <div class="seg" role="radiogroup" aria-labelledby="gstinLabel">
          <label [class.on]="gstinApplicable() === 'Yes'"><input type="radio" name="unitGstin" value="Yes" [checked]="gstinApplicable() === 'Yes'" (change)="gstinApplicable.set('Yes')" /><span>{{ 'Yes' | t: 'msme.payment.option.yes' }}</span></label>
          <label [class.on]="gstinApplicable() === 'No'"><input type="radio" name="unitGstin" value="No" [checked]="gstinApplicable() === 'No'" (change)="noGstin()" /><span>{{ 'No' | t: 'msme.payment.option.no' }}</span></label>
        </div>
        @if (submitted() && !gstinApplicable()) { <span class="pst-err">{{ 'This is required.' | t: 'msme.payment.requiredError' }}</span> }
        @if (gstinApplicable() === 'Yes') {
          <div class="pst-panel">
            <label class="pst-sub" for="gstin">{{ 'Unit GSTIN' | t: 'msme.payment.gstin.label' }}</label>
            <input id="gstin" type="text" class="form-control" name="gstin" maxlength="15" autocomplete="off" autocapitalize="characters" spellcheck="false"
                   [value]="gstin()" (input)="gstin.set(capitals($any($event.target)))" (blur)="gstinLeft.set(true)" (keydown.enter)="gstinLeft.set(true)"
                   [class.is-wrong]="gstinError()" [attr.aria-invalid]="gstinError() ? true : null" aria-describedby="gstinUnder"
                   [placeholder]="'15 characters, e.g. 07ABCDE1234F1Z5' | t: 'msme.payment.gstin.placeholder'" />
            <div class="pst-under" id="gstinUnder">
              @if (gstinError(); as e) { <p class="pst-err" role="alert" data-gstin-error>{{ e }}</p> }
              @else if (submitted() && !gstin().trim()) { <p class="pst-err">{{ 'This is required.' | t: 'msme.payment.requiredError' }}</p> }
              <p class="pst-help">{{ 'The PAN inside the GSTIN must match the PAN on your Udyam registration. If it does not, you will be asked for the correct PAN before you can pay.' | t: 'msme.payment.gstin.panHelp' }}</p>
            </div>
          </div>
        }
      </div>

      <div class="pst-q">
        <div>
          <p class="pst-qlabel" id="tdsLabel">{{ 'Will you deduct TDS on this payment?' | t: 'msme.payment.tds.questionLabel' }}</p>
          <p class="pst-help">{{ 'Choose Yes only if you must deduct tax at source. A TAN is then mandatory.' | t: 'msme.payment.tds.help' }}</p>
        </div>
        <div class="seg" role="radiogroup" aria-labelledby="tdsLabel">
          <label [class.on]="tdsDeductible() === 'Yes'"><input type="radio" name="tdsDeductible" value="Yes" [checked]="tdsDeductible() === 'Yes'" (change)="tdsDeductible.set('Yes')" /><span>{{ 'Yes' | t: 'msme.payment.option.yes' }}</span></label>
          <label [class.on]="tdsDeductible() === 'No'"><input type="radio" name="tdsDeductible" value="No" [checked]="tdsDeductible() === 'No'" (change)="noTds()" /><span>{{ 'No' | t: 'msme.payment.option.no' }}</span></label>
        </div>
        @if (submitted() && !tdsDeductible()) { <span class="pst-err">{{ 'This is required.' | t: 'msme.payment.requiredError' }}</span> }
        @if (tdsDeductible() === 'Yes') {
          <div class="pst-panel pst-tds">
            <div>
              <p class="pst-sub" id="tdsAmountLabel">{{ 'TDS rate' | t: 'msme.payment.tds.rateLabel' }}</p>
              <div class="seg" role="radiogroup" aria-labelledby="tdsAmountLabel">
                <label [class.on]="tds() === '1.5'"><input type="radio" name="tds" value="1.5" [checked]="tds() === '1.5'" (change)="tds.set('1.5')" /><span>2%</span></label>
                <label [class.on]="tds() === '7.5'"><input type="radio" name="tds" value="7.5" [checked]="tds() === '7.5'" (change)="tds.set('7.5')" /><span>10%</span></label>
              </div>
              @if (submitted() && !tds()) { <p class="pst-err">{{ 'This is required.' | t: 'msme.payment.requiredError' }}</p> }
            </div>
            <div>
              <label class="pst-sub" for="tan">{{ 'TAN number' | t: 'msme.payment.tan.label' }}</label>
              <input id="tan" type="text" class="form-control" name="tan" maxlength="10" autocomplete="off" autocapitalize="characters" spellcheck="false"
                     [value]="tan()" (input)="tan.set(capitals($any($event.target)))" (blur)="tanLeft.set(true)" (keydown.enter)="tanLeft.set(true)"
                     [class.is-wrong]="tanError()" [attr.aria-invalid]="tanError() ? true : null" aria-describedby="tanUnder"
                     [placeholder]="'10 characters, e.g. ABCD12345E' | t: 'msme.payment.tan.placeholder'" />
              <div class="pst-under" id="tanUnder">
                @if (tanError(); as e) { <p class="pst-err" role="alert" data-tan-error>{{ e }}</p> }
                @else if (submitted() && !tan().trim()) { <p class="pst-err">{{ 'This is required.' | t: 'msme.payment.requiredError' }}</p> }
              </div>
            </div>
          </div>
        }
      </div>
    </section>
  `,
  styleUrl: './pay-questions.scss',
})
export class TaxDetails implements OnInit {
  readonly gstinApplicable = model<YesNo>(null);
  readonly gstin = model('');
  readonly tdsDeductible = model<YesNo>(null);
  readonly tds = model<TaxAnswers['tds']>(null);
  readonly tan = model('');
  /** The unit's state and its GST code (the options answer); null when it is not known. */
  readonly gstState = input<GstState | null | undefined>(null);
  /** The pay button was pressed: unanswered questions say "This is required." */
  readonly submitted = input(false);

  /** The box was left (or came filled): an unfinished number is told too, until it is right. */
  protected readonly gstinLeft = signal(false);
  protected readonly tanLeft = signal(false);
  protected readonly gstinError = computed(() => gstinEntryError(this.gstin(), this.gstinLeft(), this.gstState()));
  protected readonly tanError = computed(() => tanEntryError(this.tan(), this.tanLeft()));

  ngOnInit(): void {
    this.gstinLeft.set(!!this.gstin());
    this.tanLeft.set(!!this.tan());
  }

  protected noGstin(): void {
    this.gstinApplicable.set('No');
    this.gstin.set('');
    this.gstinLeft.set(false);
  }

  protected noTds(): void {
    this.tdsDeductible.set('No');
    this.tds.set(null);
    this.tan.set('');
    this.tanLeft.set(false);
  }

  /** What is typed, in capitals; the cursor stays where it is. */
  protected capitals(box: HTMLInputElement): string {
    const text = box.value.toUpperCase();
    if (text !== box.value) {
      const at = box.selectionStart;
      box.value = text;
      box.setSelectionRange(at, at);
    }
    return text;
  }
}
