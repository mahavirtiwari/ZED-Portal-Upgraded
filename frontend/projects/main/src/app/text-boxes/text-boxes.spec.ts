import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FormsModule } from '@angular/forms';
import { plainTextInterceptor, startTextBoxes } from './start';
import { plainBody } from './text-boxes';

@Component({
  imports: [FormsModule],
  template: `<textarea [(ngModel)]="remarks"></textarea>
    <input type="text" [value]="name()" (input)="name.set($any($event.target).value)" />
    <input type="search" [(ngModel)]="find" /><input type="email" [(ngModel)]="mail" /><input type="password" [(ngModel)]="secret" />`,
})
class Page {
  remarks = '';
  readonly name = signal('');
  find = '';
  mail = '';
  secret = '';
}

const enter = (el: HTMLInputElement | HTMLTextAreaElement, value: string, caret?: number) => {
  el.value = value;
  if (caret !== undefined) el.setSelectionRange(caret, caret);
  el.dispatchEvent(new Event('input', { bubbles: true }));
};

describe('No emoji in any text box (rule 46)', () => {
  beforeAll(() => startTextBoxes(window));

  const page = async () => {
    const f = TestBed.createComponent(Page);
    document.body.append(f.nativeElement);
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    return { p: f.componentInstance, get: <T extends Element = HTMLInputElement>(s: string) => el.querySelector(s) as T };
  };

  it('drops them as they are typed, in every kind of text box, before the page reads the box', async () => {
    const { p, get } = await page();
    enter(get<HTMLTextAreaElement>('textarea'), 'Good 👍🏽 work ✅, ₹500 at 40° – “ok”\n1. सही');
    enter(get('[type=text]'), 'Asha 👩‍🏭');
    enter(get('[type=search]'), '🇮🇳ZED');
    enter(get('[type=email]'), 'a🙂@b.in');
    expect(p.remarks).toBe('Good  work , ₹500 at 40° – “ok”\n1. सही');
    expect(p.name()).toBe('Asha ');
    expect(p.find).toBe('ZED');
    expect(p.mail).toBe('a@b.in');
  });

  it('keeps the cursor where it was', async () => {
    const { get } = await page();
    const box = get<HTMLTextAreaElement>('textarea');
    enter(box, 'ab👍cd', 4);
    expect(box.value).toBe('abcd');
    expect(box.selectionStart).toBe(2);
  });

  it('cleans what the emoji panel put in at the end of its composition, for both kinds of page handlers', async () => {
    const { p, get } = await page();
    for (const s of ['textarea', '[type=text]']) {
      const box = get(s);
      box.dispatchEvent(new CompositionEvent('compositionstart', { bubbles: true }));
      box.value = 'Hi 😀';
      box.dispatchEvent(new InputEvent('input', { bubbles: true, isComposing: true }));
      box.dispatchEvent(new CompositionEvent('compositionend', { bubbles: true }));
      expect(box.value).toBe('Hi ');
    }
    expect([p.remarks, p.name()]).toEqual(['Hi ', 'Hi ']);
  });

  it('leaves a password as it is typed', async () => {
    const { p, get } = await page();
    enter(get('[type=password]'), 'Abc@123😀');
    expect(p.secret).toBe('Abc@123😀');
  });

  it('drops them from what is sent, at any depth, but not from a password; the rest is sent as it was', () => {
    const plain = { a: 'x', when: new Date(0), list: ['y'] };
    expect(plainBody(plain)).toBe(plain);
    expect(plainBody({ a: 'x😀', b: [{ c: '⭐y' }], n: 1, z: null, newPassword: 'p😀' })).toEqual({ a: 'x', b: [{ c: 'y' }], n: 1, z: null, newPassword: 'p😀' });
    const form = new FormData();
    form.append('file', new File(['1'], 'proof.pdf'));
    form.append('remarks', 'ok 👍');
    const sent = plainBody(form);
    expect(sent.get('remarks')).toBe('ok ');
    expect((sent.get('file') as File).name).toBe('proof.pdf');
  });

  it('every request of the page goes through it', () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withInterceptors([plainTextInterceptor])), provideHttpClientTesting()] });
    TestBed.inject(HttpClient).post('/api/x', { remarks: 'done ✅' }).subscribe();
    expect(TestBed.inject(HttpTestingController).expectOne('/api/x').request.body).toEqual({ remarks: 'done ' });
  });
});
