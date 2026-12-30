import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { SiteTourGroup } from '../site-tour-cards';
import type { RemotePhoto } from './remote.api';
import { TourPicker, TourUpload, tourPictureName } from './tour-picker';

/** 2026-12-30 (rule 59): choosing an evidence's pictures from the unit's site tour. */
describe('TourPicker', () => {
  let fixture: ComponentFixture<TourPicker>;
  let el: HTMLElement;
  let used: number[][];
  const photo = (id: number, name: string) => ({ id, name, url: `/p/${id}.jpg` }) as RemotePhoto;
  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const tile = (id: number) => el.querySelector<HTMLButtonElement>(`[data-tour-photo="${id}"]`);
  const section = async (key: string) => {
    el.querySelector<HTMLButtonElement>(`[data-tour-section="${key}"]`)!.click();
    await settle();
  };
  const useButton = () => el.querySelector<HTMLButtonElement>('[data-use-pictures]')!;

  async function open(inputs: Record<string, unknown> = {}) {
    fixture = TestBed.createComponent(TourPicker);
    el = fixture.nativeElement;
    used = [];
    fixture.componentInstance.use.subscribe((x) => used.push(x));
    const all = {
      groups: [{ id: 'gate', number: 1, title: 'Entrance', min: 1, max: 2, photoIds: [1, 2] }, { id: 'store', number: 2, title: 'Store', min: 1, max: 2, photoIds: [] }] as unknown as SiteTourGroup[],
      photos: [photo(1, '1. Entrance - Policy board'), photo(2, '1. Entrance'), photo(3, 'Loose picture')], max: 2, ...inputs,
    };
    for (const [k, v] of Object.entries(all)) fixture.componentRef.setInput(k, v);
    await settle();
  }

  it('shows the pictures by section, the ones without a section last', async () => {
    await open();
    expect([...el.querySelectorAll('.tp-s')].map((s) => s.textContent!.trim().replace(/\s+/g, ' '))).toEqual(['1Entrance2', '2Store0', '·Other pictures1']);
    expect([tile(1)!.querySelector('b')!.textContent, tile(2)!.querySelector('b')!.textContent, tile(3)]).toEqual(['Policy board', 'Entrance', null]);
    await section('store');
    expect(el.querySelector('.tp-none')!.textContent).toContain('No picture in this section yet.');
    await section('__other');
    expect(tile(3)).not.toBeNull();
  });

  it('chooses across sections up to the most allowed', async () => {
    await open();
    expect(useButton().disabled).toBe(true);
    tile(1)!.click();
    tile(2)!.click();
    await section('__other');
    tile(3)!.click();
    await settle();
    expect(el.querySelector('[role="alert"]')!.textContent).toBe('At most 2 pictures can be chosen here.');
    useButton().click();
    expect(used).toEqual([[1, 2]]);
  });

  it('starts from the pictures given before, and one picture is replaced by the next', async () => {
    await open({ max: 1, selected: [1] });
    expect(tile(1)!.getAttribute('aria-pressed')).toBe('true');
    expect(useButton().disabled).toBe(true);
    tile(2)!.click();
    await settle();
    useButton().click();
    expect(used).toEqual([[2]]);
  });

  it('chooses a picture just added', async () => {
    await open();
    tile(1)!.click();
    fixture.componentRef.setInput('photos', [photo(1, '1. Entrance'), photo(9, 'New')]);
    fixture.componentRef.setInput('added', 9);
    await settle();
    useButton().click();
    expect(used).toEqual([[1, 9]]);
  });

  it('a new picture goes to the open section, or to Other pictures when that is full', async () => {
    await open();
    const sent: TourUpload[] = [];
    fixture.componentInstance.upload.subscribe((x) => sent.push(x));
    const add = async () => {
      (fixture.componentInstance as unknown as { draft: { set(v: string): void } }).draft.set('data:image/jpeg;base64,AA');
      await settle();
      el.querySelector<HTMLButtonElement>('[data-add-picture]')!.click();
    };
    await add();   // Entrance has 2 of 2
    await section('store');
    await add();
    expect(sent.map((s) => s.section)).toEqual(['', 'store']);
  });

  it('names a picture without its section', () => {
    expect(tourPictureName('2. Store - Fire bucket', 'Store')).toBe('Fire bucket');
    expect(tourPictureName('2. Store', 'Store')).toBe('Store');
    expect(tourPictureName(null, null)).toBe('Other pictures');
  });
});
