import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { TreeMember } from '../linkage/linkage.api';
import { OrgPeoplePanel } from './org-people-panel';

// 2026-12-15 (the user: "the organisation have 100+ consultants. How you are going to show them?").
describe('OrgPeoplePanel', () => {
  const people: TreeMember[] = Array.from({ length: 60 }, (_, i) => ({
    id: `ZED${String(i + 1).padStart(3, '0')}`, name: `Person ${i + 1}`, roleId: i % 4 === 0 ? 33 : 3, active: i !== 5, states: [], levels: [], openCases: i < 3 ? 1 : 0,
  }));

  function create() {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient()] });
    const f = TestBed.createComponent(OrgPeoplePanel);
    f.componentRef.setInput('orgId', 'CO1');
    f.componentRef.setInput('name', 'Big Org');
    f.componentRef.setInput('members', people);
    f.detectChanges();
    return { f, el: f.nativeElement as HTMLElement };
  }

  it('shows 25 at a time, with chips that count and filter, and a search', () => {
    const { f, el } = create();
    expect(el.querySelectorAll('[data-member]').length).toBe(25);
    expect(el.querySelector('[data-more]')!.textContent).toContain('Showing 25 of 60');
    (el.querySelector('[data-more] button') as HTMLButtonElement).click();
    f.detectChanges();
    expect(el.querySelectorAll('[data-member]').length).toBe(50);
    expect([...el.querySelectorAll('.op-chip')].map((c) => c.textContent!.replace(/\s+/g, ' ').trim()))
      .toEqual(['All 60', 'Technical expert 15', 'Assessor 45', 'With open cases 3', 'Disabled 1']);
    (el.querySelector('[data-chip="disabled"]') as HTMLButtonElement).click();
    f.detectChanges();
    expect([...el.querySelectorAll('[data-member]')].map((x) => x.getAttribute('data-member'))).toEqual(['ZED006']);
    (el.querySelector('[data-chip="all"]') as HTMLButtonElement).click();
    const search = el.querySelector('input') as HTMLInputElement;
    search.value = 'person 12';
    search.dispatchEvent(new Event('input'));
    f.detectChanges();
    expect([...el.querySelectorAll('[data-member]')].map((x) => x.getAttribute('data-member'))).toEqual(['ZED012']);
    expect(el.querySelector('.op-all')!.textContent).toContain('Open all 60');
  });
});
