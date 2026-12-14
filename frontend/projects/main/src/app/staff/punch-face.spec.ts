import { faceMismatchCount } from './attendance-board';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PunchFace, faceTag } from './punch-face';

describe('PunchFace', () => {
  let fixture: ComponentFixture<PunchFace>;
  let el: HTMLElement;

  async function create(inputs: Record<string, unknown>) {
    await TestBed.configureTestingModule({ imports: [PunchFace] }).compileComponents();
    fixture = TestBed.createComponent(PunchFace);
    for (const [k, v] of Object.entries(inputs)) fixture.componentRef.setInput(k, v);
    el = fixture.nativeElement;
    fixture.detectChanges();
  }

  it('names every status of the server', () => {
    expect(faceTag('Match')?.label).toBe('Face matched');
    expect(faceTag('Mismatch')).toEqual({ label: 'Face mismatch', tone: 'bad' });
    expect(faceTag('NoFace')?.label).toBe('No face');
    expect(faceTag('MultipleFaces')?.label).toBe('More than one face');
    expect(faceTag('NoReference')?.label).toBe('No reference photo');
    expect(faceTag('Error')?.label).toBe('Face not checked');
    // 2026-12-14: the head-turned selfie showed no live face (a photo of a screen or a print).
    expect(faceTag('NotLive')).toEqual({ label: 'Not a live photo', tone: 'bad' });
    expect(faceTag(null)).toBeNull();
    expect(faceTag('')).toBeNull();
  });

  it('shows nothing for a punch before the face check', async () => {
    await create({ status: null });
    expect(el.querySelector('[data-face-tag]')).toBeNull();
  });

  it('opens the side panel with the selfie and the registered photo side by side', async () => {
    await create({ status: 'Mismatch', score: 0.2134, attempts: 3, selfieUrl: '/api/selfie.jpg', referenceUrl: '/api/staff/face-photos/A1?v=1', subtitle: 'A. Kumar' });
    const tag = el.querySelector('[data-face-tag]') as HTMLButtonElement;
    expect(tag.textContent?.trim()).toBe('Face mismatch');
    expect(el.querySelector('[data-drawer="punch-face"]')).toBeNull();
    tag.click();
    fixture.detectChanges();
    const drawer = el.querySelector('[data-drawer="punch-face"]') as HTMLElement;
    expect(drawer).not.toBeNull();
    const imgs = Array.from(drawer.querySelectorAll('img')).map((i) => i.getAttribute('src'));
    expect(imgs).toEqual(['/api/selfie.jpg', '/api/staff/face-photos/A1?v=1']);
    expect(drawer.textContent).toContain('0.21');
    expect(drawer.textContent).toContain('A. Kumar');
    (drawer.querySelector('.sd-x') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(el.querySelector('[data-drawer="punch-face"]')).toBeNull();
  });

  it('says when the punch was not checked in the app (offline queue) and when there is no registered photo', async () => {
    await create({ status: 'NoReference', attempts: 0, selfieUrl: '/api/s.jpg', referenceUrl: null });
    (el.querySelector('[data-face-tag]') as HTMLButtonElement).click();
    fixture.detectChanges();
    const text = el.querySelector('[data-drawer="punch-face"]')!.textContent ?? '';
    expect(text).toContain('No registered photo');
    expect(text).toContain('offline queue');
  });
});

// 2026-12-14: a selfie that was not live is flagged like a mismatch in the attendance summary.
describe('faceMismatchCount', () => {
  it('counts the mismatches and the selfies that were not live', () => {
    expect(faceMismatchCount([
      { LoginFaceStatus: 'Mismatch', LogoutFaceStatus: 'NotLive' },
      { LoginFaceStatus: 'Match', LogoutFaceStatus: 'NoReference' },
      { LoginFaceStatus: 'NotLive', LogoutFaceStatus: null },
    ])).toBe(3);
  });
});
