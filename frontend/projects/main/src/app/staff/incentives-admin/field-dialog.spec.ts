import { TestBed } from '@angular/core/testing';
import { FieldDialogComponent } from './field-dialog';
import { FormField } from './schemes-admin.api';

/** 2026-11-20 (phase 2): a checked field's "Checked at" (desktop / onsite / both) in the Desktop + Onsite flow. */
describe('FieldDialogComponent: checked at', () => {
  const field: FormField = { key: 'installed', label: 'Machine installed', type: 'yesno', required: true, assessorChecks: true, options: [], isClaim: false };

  async function render(onsiteFlow: boolean, f: FormField = field) {
    const fixture = TestBed.createComponent(FieldDialogComponent);
    fixture.componentRef.setInput('field', f);
    fixture.componentRef.setInput('onsiteFlow', onsiteFlow);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  it('asks where a checked field is checked only in the Desktop + Onsite flow, and saves the choice', async () => {
    expect((await render(false)).nativeElement.querySelector('#fd-stage')).toBeNull();

    const fixture = await render(true);
    const el = fixture.nativeElement as HTMLElement;
    const select = el.querySelector('#fd-stage') as HTMLSelectElement;
    expect([...select.options].map((o) => o.textContent!.trim())).toEqual(['Desktop', 'Onsite (at the visit)', 'Desktop and onsite']);
    select.value = select.options[1].value;
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    const saved = vi.fn();
    fixture.componentInstance.saved.subscribe(saved);
    (el.querySelector('#fd-ok') as HTMLButtonElement).click();
    expect(saved).toHaveBeenCalledWith(expect.objectContaining({ key: 'installed', checkStage: 'onsite' }));
  });

  it('stores nothing for the desktop default or a field the assessor does not check', async () => {
    const fixture = await render(true, { ...field, checkStage: 'both', assessorChecks: false });
    expect(fixture.nativeElement.querySelector('#fd-stage')).toBeNull();
    const saved = vi.fn();
    fixture.componentInstance.saved.subscribe(saved);
    (fixture.nativeElement.querySelector('#fd-ok') as HTMLButtonElement).click();
    expect(saved).toHaveBeenCalledWith(expect.objectContaining({ checkStage: null }));
  });
});

/** 2026-11-20 (no duplicate claims): the "Unique" tick of a text, number, amount or date field. */
describe('FieldDialogComponent: unique', () => {
  async function render(f: FormField) {
    const fixture = TestBed.createComponent(FieldDialogComponent);
    fixture.componentRef.setInput('field', f);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  it('offers the tick for a text field and saves it', async () => {
    const fixture = await render({ key: 'invoice_no', label: 'Invoice No', type: 'text', required: true, assessorChecks: false, options: [], isClaim: false, maxLength: 50 });
    // 2026-12-09: the length is in characters, and the box says so.
    expect(fixture.nativeElement.querySelector('label[for=fd-maxlength]').textContent.trim()).toBe('Maximum length (characters)');
    const el = fixture.nativeElement as HTMLElement;
    (el.querySelector('#fd-unique') as HTMLInputElement).click();
    fixture.detectChanges();
    await fixture.whenStable();
    const saved = vi.fn();
    fixture.componentInstance.saved.subscribe(saved);
    (el.querySelector('#fd-ok') as HTMLButtonElement).click();
    expect(saved).toHaveBeenCalledWith(expect.objectContaining({ key: 'invoice_no', unique: true }));
  });

  it('2026-12-29: says which field the value is unique with, and keeps it', async () => {
    const fixture = await render({ key: 'invoice_no', label: 'Invoice/Bill No.', type: 'text', required: true, assessorChecks: false, options: [], isClaim: false, unique: true, uniqueWith: 'certificate.certificate_no' });
    fixture.componentRef.setInput('uniqueWith', 'Certificate Number');
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('#fd-unique')!.closest('label')!.textContent).toContain('Unique together with "Certificate Number"');
    const saved = vi.fn();
    fixture.componentInstance.saved.subscribe(saved);
    (el.querySelector('#fd-ok') as HTMLButtonElement).click();
    expect(saved).toHaveBeenCalledWith(expect.objectContaining({ unique: true, uniqueWith: 'certificate.certificate_no' }));
  });

  it('has no tick for a document, and never stores one', async () => {
    const fixture = await render({ key: 'invoice_copy', label: 'Copy of Invoice', type: 'document', required: true, assessorChecks: false, options: [], isClaim: false, maxFiles: 3, unique: true });
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('#fd-unique')).toBeNull();
    const saved = vi.fn();
    fixture.componentInstance.saved.subscribe(saved);
    (el.querySelector('#fd-ok') as HTMLButtonElement).click();
    expect(saved).toHaveBeenCalledWith(expect.objectContaining({ unique: false, maxFiles: 3 }));
  });
});

/** 2026-12-09 (the user: "Please add the upload limit also"): a document's files and the size of each file. */
describe('FieldDialogComponent: upload limit', () => {
  async function render(f: FormField) {
    const fixture = TestBed.createComponent(FieldDialogComponent);
    fixture.componentRef.setInput('field', f);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  it('starts a new document at 1 file of 5 MB and saves a smaller size', async () => {
    const fixture = await render({ key: 'invoice_copy', label: 'Copy of Invoice', type: 'document', required: true, assessorChecks: false, options: [], isClaim: false });
    const el = fixture.nativeElement as HTMLElement;
    const files = el.querySelector('#fd-files') as HTMLSelectElement;
    const size = el.querySelector('#fd-file-mb') as HTMLSelectElement;
    expect(files.selectedOptions[0].textContent!.trim()).toBe('1');
    expect([...size.options].map((o) => o.textContent!.trim())).toEqual(['1 MB', '2 MB', '3 MB', '4 MB', '5 MB']);
    expect(size.selectedOptions[0].textContent!.trim()).toBe('5 MB');
    expect(el.textContent).toContain('The unit uploads PDF, JPG or PNG files.');
    const saved = vi.fn();
    fixture.componentInstance.saved.subscribe(saved);
    (el.querySelector('#fd-ok') as HTMLButtonElement).click();
    expect(saved).toHaveBeenLastCalledWith(expect.objectContaining({ maxFiles: 1, maxFileMb: null }));

    size.value = size.options[1].value;
    size.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    (el.querySelector('#fd-ok') as HTMLButtonElement).click();
    expect(saved).toHaveBeenLastCalledWith(expect.objectContaining({ maxFileMb: 2 }));
  });
});

/** 2026-12-30 (old-versus-new rule 50): the Admin says which document is the certificate. */
describe('FieldDialogComponent: the certificate', () => {
  async function render(f: FormField) {
    const fixture = TestBed.createComponent(FieldDialogComponent);
    fixture.componentRef.setInput('field', f);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }
  const base = { key: 'copy', label: 'Copy of Certificate', required: true, assessorChecks: true, options: [], isClaim: false };

  it('offers the tick for a document only, and saves it', async () => {
    expect((await render({ ...base, type: 'text' })).nativeElement.querySelector('#fd-certificate')).toBeNull();
    const fixture = await render({ ...base, type: 'document' });
    const el = fixture.nativeElement as HTMLElement;
    (el.querySelector('#fd-certificate') as HTMLInputElement).click();
    fixture.detectChanges();
    await fixture.whenStable();
    const saved = vi.fn();
    fixture.componentInstance.saved.subscribe(saved);
    (el.querySelector('#fd-ok') as HTMLButtonElement).click();
    expect(saved).toHaveBeenCalledWith(expect.objectContaining({ key: 'copy', isCertificate: true }));
  });
});
