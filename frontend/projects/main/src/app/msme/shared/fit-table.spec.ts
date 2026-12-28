import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FitTable } from './fit-table';

@Component({ imports: [FitTable], template: '<table zedFitTable><tbody><tr><td>a</td></tr></tbody></table>' })
class Host {}

describe('FitTable', () => {
  const width = window.innerWidth;
  afterEach(() => {
    vi.restoreAllMocks();
    window.innerWidth = width;
  });

  /** jsdom has no layout: the card's room and the width the columns need are given. */
  async function table(viewport: number, room: number, needs: number): Promise<HTMLTableElement> {
    window.innerWidth = viewport;
    vi.spyOn(HTMLElement.prototype, 'offsetWidth', 'get').mockImplementation(function (this: HTMLElement) {
      return this.classList.contains('is-cards') ? room : Math.max(room, needs);
    });
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    return fixture.nativeElement.querySelector('table');
  }

  it('stays a table while its columns fit the card', async () => {
    expect((await table(1366, 733, 600)).classList.contains('is-cards')).toBe(false);
  });

  it('becomes cards when its columns need more than the card', async () => {
    expect((await table(1366, 733, 760)).classList.contains('is-cards')).toBe(true);
  });

  it('is always cards on a phone', async () => {
    expect((await table(375, 330, 200)).classList.contains('is-cards')).toBe(true);
  });
});
