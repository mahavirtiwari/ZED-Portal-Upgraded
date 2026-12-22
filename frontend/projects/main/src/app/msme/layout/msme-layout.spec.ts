import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { AuthService, PortalLinksService } from '@zed/shared';
import { BHASHINI_LANGUAGE_KEY, BHASHINI_PLUGIN_SRC, BhashiniMenu } from './bhashini-menu';
import { MsmeLayout, sectionOf } from './msme-layout';
import { NOTIFICATIONS_API, NotificationBell } from './notification-bell';

async function settle(fixture: { detectChanges(): void; whenStable(): Promise<unknown> }) {
  fixture.detectChanges();
  await new Promise((r) => setTimeout(r));
  await fixture.whenStable();
  fixture.detectChanges();
}

describe('MsmeLayout (2026-11-17 applicant designs)', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [MsmeLayout],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
  });

  afterEach(() => {
    document.querySelectorAll('script[data-zed-bhashini]').forEach((s) => s.remove());
    delete (window as { __zedBhashiniHost?: HTMLElement }).__zedBhashiniHost;
  });

  it('shows the six menu items, the Bhashini language menu and the bell', async () => {
    const fixture = TestBed.createComponent(MsmeLayout);
    const http = TestBed.inject(HttpTestingController);
    await settle(fixture);
    for (const r of http.match(() => true)) r.flush(r.request.url === NOTIFICATIONS_API ? { unread: 0, items: [] } : null);
    await settle(fixture);
    const el: HTMLElement = fixture.nativeElement;
    expect([...el.querySelectorAll('#msme-menu .me-auto .nav-link')].map((a) => a.textContent!.trim()))
      .toEqual(['Home', 'Certifications', 'Incentives', 'My Documents', 'Profile', 'Feedback', 'Help']);
    // 2026-12-19 (security audit M-10): only the language button until the applicant presses it.
    expect(el.querySelector('zed-bhashini-menu .bh-open')).not.toBeNull();
    // 2026-12-22 (the user): the plugin's own language icon (its two letters' paths), white, 32 px, not a generic translate glyph.
    const icon = el.querySelector('zed-bhashini-menu .bh-open svg')!;
    expect(icon.getAttribute('width')).toBe('32');
    expect(icon.querySelectorAll('path').length).toBeGreaterThan(0);
    expect([...icon.querySelectorAll('path')].every((p) => p.getAttribute('fill') === '#ffffff')).toBe(true);
    expect(document.querySelector(`script[src="${BHASHINI_PLUGIN_SRC}"]`)).toBeNull();
    (el.querySelector('zed-bhashini-menu .bh-open') as HTMLButtonElement).click();
    expect(el.querySelector('zed-bhashini-menu .bhashini-plugin-container')).not.toBeNull();
    expect(document.querySelector(`script[src="${BHASHINI_PLUGIN_SRC}"]`)!.getAttribute('language-icon-color')).toBe('#ffffff');
    expect(el.querySelector('zed-notification-bell')).not.toBeNull();
    expect(el.querySelector('.msme-footer')!.textContent).toContain('All Rights Reserved');
    // 2026-11-23 (the user: "remove it from applicant page also"): no links in the footer.
    expect(el.querySelectorAll('.msme-footer a').length).toBe(0);
  });

  it('names the signed-in unit by the plant chosen at registration, else the account name (2026-12-12)', async () => {
    const auth = TestBed.inject(AuthService);
    auth.setUser({ userId: 'ZEDMSME000001', userName: 'Acme Enterprise', roleId: 5, role: 'Msme', unitName: 'Acme Unit 2' });
    const fixture = TestBed.createComponent(MsmeLayout);
    const http = TestBed.inject(HttpTestingController);
    await settle(fixture);
    for (const r of http.match(() => true)) r.flush(r.request.url === NOTIFICATIONS_API ? { unread: 0, items: [] } : null);
    await settle(fixture);
    const menu = () => (fixture.nativeElement as HTMLElement).querySelector('.user-menu > button')!.textContent!.trim();
    expect(menu()).toBe('AAcme Unit 2');
    auth.setUser({ userId: 'ZEDMSME000001', userName: 'Acme Enterprise', roleId: 5, role: 'Msme' });
    await settle(fixture);
    expect(menu()).toBe('AAcme Enterprise');
  });

  // 2026-12-14 (the user): Help opens the Contact ZED link of Admin → Links in a new tab, as the ZED MSME app does; Feedback has its page.
  it('Help opens the Admin link in a new tab', async () => {
    const help = async (contact: string | null) => {
      TestBed.overrideProvider(PortalLinksService, { useValue: { url: (k: string) => (k === 'contact' ? contact : null) } });
      const fixture = TestBed.createComponent(MsmeLayout);
      await settle(fixture);
      TestBed.inject(HttpTestingController).match(() => true).forEach((r) => r.flush(r.request.url === NOTIFICATIONS_API ? { unread: 0, items: [] } : null));
      await settle(fixture);
      return (fixture.nativeElement as HTMLElement).querySelector<HTMLAnchorElement>('[data-help]')!;
    };
    const link = await help('https://help.example/contact-us');
    expect(link.getAttribute('href')).toBe('https://help.example/contact-us');
    expect(link.target).toBe('_blank');
    expect(sectionOf('/msme/feedback')).toBe('feedback');
  });

  it('Help is the portal form while the Admin switched the Contact ZED link off', async () => {
    TestBed.overrideProvider(PortalLinksService, { useValue: { url: () => null } });
    const fixture = TestBed.createComponent(MsmeLayout);
    await settle(fixture);
    TestBed.inject(HttpTestingController).match(() => true).forEach((r) => r.flush(r.request.url === NOTIFICATIONS_API ? { unread: 0, items: [] } : null));
    await settle(fixture);
    const link = (fixture.nativeElement as HTMLElement).querySelector<HTMLAnchorElement>('[data-help]')!;
    expect(link.getAttribute('href')).toBe('/msme/contact');
    expect(link.target).toBe('');
  });

  it('marks the menu item of each page', () => {
    expect(sectionOf('/msme/dashboard')).toBe('home');
    expect(sectionOf('/msme/dashboard#certifications')).toBe('certifications');
    expect(sectionOf('/msme/certification/Silver')).toBe('certifications');
    expect(sectionOf('/msme/payment/result?x=1')).toBe('certifications');
    expect(sectionOf('/msme/handholding/Silver/payment')).toBe('incentives');
    expect(sectionOf('/msme/financial-assistance')).toBe('incentives');
    expect(sectionOf('/msme/change-password')).toBe('profile');
    expect(sectionOf('/msme/documents')).toBe('other');
  });
});

@Component({ imports: [BhashiniMenu], template: `@if (show) { <zed-bhashini-menu /> }` })
class BhashiniHost {
  show = true;
}

describe('BhashiniMenu', () => {
  afterEach(() => {
    document.querySelectorAll('script[data-zed-bhashini]').forEach((s) => s.remove());
    delete (window as { __zedBhashiniHost?: HTMLElement }).__zedBhashiniHost;
  });

  afterEach(() => localStorage.removeItem(BHASHINI_LANGUAGE_KEY));

  it('loads the plugin only when asked, once, and gives its menu back to the next header', async () => {
    const fixture = TestBed.configureTestingModule({ imports: [BhashiniHost] }).createComponent(BhashiniHost);
    fixture.detectChanges();
    expect(document.querySelectorAll('script[data-zed-bhashini]').length).toBe(0);
    (fixture.nativeElement.querySelector('.bh-open') as HTMLButtonElement).click();
    fixture.detectChanges();
    const script = document.querySelector('script[data-zed-bhashini]') as HTMLScriptElement;
    script.dispatchEvent(new Event('load'));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.bh-open')).toBeNull();
    const container = fixture.nativeElement.querySelector('.bhashini-plugin-container') as HTMLElement;
    container.textContent = 'menu built by the plugin';
    fixture.componentInstance.show = false;
    fixture.detectChanges();
    fixture.componentInstance.show = true;
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.bhashini-plugin-container')).toBe(container);
    expect(document.querySelectorAll('script[data-zed-bhashini]').length).toBe(1);
  });

  it('loads at once when the applicant chose another language before', () => {
    localStorage.setItem(BHASHINI_LANGUAGE_KEY, 'hi');
    const fixture = TestBed.configureTestingModule({ imports: [BhashiniHost] }).createComponent(BhashiniHost);
    fixture.detectChanges();
    expect(document.querySelectorAll('script[data-zed-bhashini]').length).toBe(1);
  });

  it('keeps the button when the plugin cannot be reached', () => {
    const fixture = TestBed.configureTestingModule({ imports: [BhashiniHost] }).createComponent(BhashiniHost);
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('.bh-open') as HTMLButtonElement).click();
    (document.querySelector('script[data-zed-bhashini]') as HTMLScriptElement).dispatchEvent(new Event('error'));
    fixture.detectChanges();
    expect(document.querySelectorAll('script[data-zed-bhashini]').length).toBe(0);
    expect(fixture.nativeElement.querySelector('.bhashini-plugin-container')).toBeNull();
    expect(fixture.nativeElement.querySelector('.bh-open')).not.toBeNull();
  });
});

describe('NotificationBell', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [NotificationBell], providers: [provideHttpClient(), provideHttpClientTesting()] });
  });

  it('shows the unread count, lists the notifications and marks them read when opened', async () => {
    const fixture = TestBed.createComponent(NotificationBell);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(NOTIFICATIONS_API).flush({
      unread: 1,
      items: [
        { at: '2026-11-17T10:00:00', text: 'Payment of Rs. 0 successfully received', level: 'Silver', module: 'Handholding' },
        { at: '2026-11-14T10:00:00', text: 'Desktop verification completed', level: 'Bronze', module: 'Certification' },
      ],
    });
    await settle(fixture);
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('[data-unread]')!.textContent!.trim()).toBe('1');

    (el.querySelector('.nb-btn') as HTMLButtonElement).click();
    await settle(fixture);
    http.expectOne({ method: 'POST', url: `${NOTIFICATIONS_API}/seen` }).flush(null);
    expect(el.querySelector('[data-unread]')).toBeNull();
    const items = [...el.querySelectorAll('.nb-list li')];
    expect(items.length).toBe(2);
    expect(items[0].classList).toContain('nb-new');
    expect(items[0].textContent).toContain('Silver · Handholding');
    expect(items[1].classList).not.toContain('nb-new');
    http.verify();
  });

  it('says so when there is nothing yet', async () => {
    const fixture = TestBed.createComponent(NotificationBell);
    TestBed.inject(HttpTestingController).expectOne(NOTIFICATIONS_API).flush({ unread: 0, items: [] });
    await settle(fixture);
    (fixture.nativeElement.querySelector('.nb-btn') as HTMLButtonElement).click();
    await settle(fixture);
    expect(fixture.nativeElement.querySelector('[data-no-notifications]')).not.toBeNull();
  });
});

// 2026-12-14 (the user: "Home button is not functioning. It is not routing to dashboard."): the router kept the scroll
// position, so Home from the dashboard's Certifications section left the page where it was.
describe('MsmeLayout scroll on navigation', () => {
  @Component({ template: '<p>page</p>' })
  class Page {}

  it('opens Home and every new page at the top; a query change keeps its place', async () => {
    await TestBed.configureTestingModule({
      imports: [MsmeLayout],
      providers: [provideRouter([{ path: 'msme/dashboard', component: Page }, { path: 'msme/documents', component: Page }]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    const scroll = vi.spyOn(window, 'scrollTo').mockImplementation(() => undefined);
    const fixture = TestBed.createComponent(MsmeLayout);
    await settle(fixture);
    const router = TestBed.inject(Router);

    await router.navigateByUrl('/msme/documents');
    expect(scroll).toHaveBeenCalledWith({ top: 0 });
    scroll.mockClear();
    await router.navigateByUrl('/msme/documents?type=cert');
    expect(scroll).not.toHaveBeenCalled();
    await router.navigateByUrl('/msme/dashboard#certifications');
    expect(scroll).not.toHaveBeenCalled();
    await router.navigateByUrl('/msme/dashboard');
    expect(scroll).toHaveBeenCalledWith({ top: 0 });
    scroll.mockRestore();
    TestBed.inject(HttpTestingController).match(() => true);
  });
});
