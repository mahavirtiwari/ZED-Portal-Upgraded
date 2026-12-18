import { HttpClient } from '@angular/common/http';
import { Component, ElementRef, HostListener, computed, effect, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { PagedView, PagerComponent } from '../pager';
import { UnitEmailMatch } from '../unit-email-search';
import { ASSESSMENT_SYSTEM, Expanded, STATES, num, text, useLegacyPortal } from './assessment-shared';
import { LevelMedal } from './level-medal';
import { AssessmentApi, ListFilter, Row } from './assessment.api';
import { HANDHOLDING_LEVEL_CODES, levelCodes, levelName } from '../../msme/shared/levels';
import { PageHead } from '../../msme/shared/page-head';
import { staffCrumbs } from '../staff-crumbs';
import { ChipFilter } from '../chip-filter';
import { RowMenu, RowMenuItem } from '../row-menu';
import { ToastService } from '../toast';
import { AttentionService } from '../attention';
import { TextPipe, t } from '../../content/page-text';
import { NewTab } from '../new-tab';
import { PersonLink } from '../linkage/person-link';
import { SamePanCount } from '../msme-profile/same-pan';
import { SideDrawer } from '../side-drawer';
import { LoginScopeService } from '../login-scope';
import { AllotListStyle } from './allot-list-style';

// ---------------------------------------------------------------- dates (shared with the results and monitoring pages)

const MONTHS = ['january', 'february', 'march', 'april', 'may', 'june', 'july', 'august', 'september', 'october', 'november', 'december'];

/** A date of the rows: ISO ("2026-11-11T10:20:00") or the procedures' "November 11, 2026" / "Nov 11, 2026". Null otherwise. */
export function toDate(value: unknown): Date | null {
  if (value === null || value === undefined || value === '') return null;
  const s = String(value).trim();
  const m = /^([A-Za-z]+)\.? (\d{1,2}),? (\d{4})/.exec(s);
  if (m) {
    const month = MONTHS.findIndex((x) => x.startsWith(m[1].toLowerCase().slice(0, 3)));
    return month < 0 ? null : new Date(Number(m[3]), month, Number(m[2]));
  }
  if (!/^\d{4}-\d{2}-\d{2}/.test(s)) return null;
  const d = new Date(s);
  return isNaN(d.getTime()) ? null : d;
}

/** Whole days from today to the date (negative: past); null without a date. */
export function daysUntil(value: unknown, today = new Date()): number | null {
  const d = toDate(value);
  if (!d) return null;
  const a = Date.UTC(d.getFullYear(), d.getMonth(), d.getDate());
  const b = Date.UTC(today.getFullYear(), today.getMonth(), today.getDate());
  return Math.round((a - b) / 86_400_000);
}

/** "11 Nov 2026" ('' without a date). */
export function shortDate(value: unknown): string {
  const d = toDate(value);
  return d ? d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' }) : '';
}

/** "6 days", "1 day", "Today". */
export function dayCount(n: number): string {
  return n === 0 ? t('staff.allot.waiting.todayLabel', 'Today')
    : n === 1 ? t('staff.allot.waiting.dayLabel', '{count} day', { count: n }) : t('staff.allot.waiting.daysLabel', '{count} days', { count: n });
}

/** District and state of the unit ("Pune, Maharashtra"); the full address when the portal's rows have no district / state. */
export function place(s: Row): string {
  const parts = [text(s, 'PDistrictName'), text(s, 'PStateName')].filter((p) => p.trim());
  return parts.length ? parts.join(', ') : text(s, 'UnitAddress');
}

// ---------------------------------------------------------------- the case's flow

/**
 * 2026-12-11 (the user: "Mode of assessment" column): the flow the case keeps (the API's AssessmentFlow, migration 0117), as Admin →
 * Certification Levels names it. '' when the row has none.
 */
export function flowLabel(flow: unknown): string {
  switch (String(flow ?? '').trim()) {
    case 'Desktop': return t('staff.allot.flow.desktop', 'Desktop only');
    case 'DesktopRemote': return t('staff.allot.flow.desktopRemote', 'Desktop + Remote');
    case 'DesktopOnsite': return t('staff.allot.flow.desktopOnsite', 'Desktop + Onsite');
    case 'Remote': return t('staff.allot.flow.remote', 'Remote only');
    case 'Onsite': return t('staff.allot.flow.onsite', 'Onsite only');
    default: return '';
  }
}

// ---------------------------------------------------------------- the allot side panel

export interface BulkResult {
  zedId: string;
  certification: string;
  allotted: boolean;
  message: string;
}

interface BulkResponse {
  allotted: number;
  refused: number;
  results: BulkResult[];
}

interface Choice {
  userId: string;
  userName: string;
  /** How many of the chosen units this agency may take (the API's list for each unit). */
  takes: number;
  /** 2026-11-18 (expenditure monitoring): its PO for the level is used up, or (2026-12-11) it has none: allotment stopped (why: `poMessage`). */
  stopped: boolean;
  poMessage: string | null;
  /** The PO's cases left (null: no PO, no limit). */
  poLeft: number | null;
}

/** Most units in one bulk allotment (the API's limit). */
export const BULK_LIMIT = 100;

/**
 * 2026-11-17 (approved popup-05): "Allot assessment" for one unit or several (bulk). The agencies are the ones the API offers
 * for each unit (allot/agencies: active, of the unit's state and sector, allowed for the level); for several units each
 * agency says how many of them it may take. One unit posts the single allotment (POST allot); several post allot/bulk, which
 * applies the same checks to each unit and answers per unit.
 * <p>2026-12-11 (the user picked option A of allot-dialog-options.html): the History-style right side panel (zed-side-drawer) in
 * place of the centred pop-up. The unit card on top (its mode of assessment, waiting time and the SPOC's e-mail on its own line),
 * the agencies that may be allotted as cards, and the ones that may not (no purchase order, or a used-up one) grouped below with
 * the PO message. No "Covers <state>" on each agency: every agency offered covers the unit's state, so the note says it once.</p>
 * <p>2026-12-11 (the user: 50+ agencies meant a long scroll): the agency cards became one "Select agency" drop-down with its own
 * search box. Agencies that can be allotted first (PO tag), those that cannot greyed out below with the PO message; the picked
 * one is repeated in a card under the drop-down.</p>
 */
@Component({
  selector: 'zed-allot-dialog',
  imports: [FormsModule, TextPipe, SamePanCount, SideDrawer, LevelMedal],
  template: `
    <zed-side-drawer id="allot-drawer" [title]="title()" [subtitle]="subtitle()" (closed)="close()">
      @if (results(); as r) {
        <p class="ad-sum">{{ '{count} allotted' | t: 'staff.allot.dialog.allotted.text' : { count: count(r, true) } }} · {{ '{count} not allotted' | t: 'staff.allot.dialog.notAllotted.text' : { count: count(r, false) } }}</p>
        <ul class="ad-res">
          @for (x of r; track x.zedId + x.certification) {
            <li [class.no]="!x.allotted"><b>{{ x.zedId }}</b> {{ x.certification }}<small>{{ x.allotted ? ('Allotted' | t: 'staff.allot.dialog.resultAllottedLabel') : x.message }}</small></li>
          }
        </ul>
      } @else {
        @if (one(); as u) {
          <!-- 2026-12-12 (approved allot-panel-2026-12-12.html): tags, a Location / Paid on / Waiting strip and the SPOC lines. -->
          <div class="ad-unit">
            <div class="ad-top">
              <b class="ad-uname">{{ col(u, 'PUnitName') }}</b>
              <div class="ad-tags">
                <span class="ad-tag ad-tid">{{ col(u, 'ZedId') }}</span><zed-level-medal [level]="col(u, 'Certification')" />
                @if (consultancy) { <span class="ad-tag">{{ 'Milestone {milestone}' | t: 'staff.allot.dialog.milestoneLabel' : { milestone: col(u, 'NcCount') } }}</span> }
                @if (col(u, 'EnterpriseTypee')) { <span class="ad-tag">{{ col(u, 'EnterpriseTypee') }}</span> }
                @if (flow(u)) { <span class="ad-tag ad-mode" data-flow>{{ flow(u) }}</span> }
              </div>
            </div>
            @let f = fact(u);
            @if (place(u) || f) {
              <div class="ad-facts">
                @if (place(u)) { <div><span>{{ 'Location' | t: 'staff.allot.dialog.fact.location' }}</span><b>{{ place(u) }}</b></div> }
                @if (f) {
                  <div><span>{{ f.label }}</span><b>{{ f.date }}</b></div>
                  @if (f.wait !== null) { <div><span>{{ 'Waiting' | t: 'staff.allot.dialog.fact.waiting' }}</span><b [class.ad-late]="f.wait > 7" data-wait>{{ dayCount(f.wait) }}</b></div> }
                }
              </div>
            }
            @if (consultancy && num(u, 'SamePanCount') > 0) {
              <div class="ad-pan"><zed-same-pan-count variant="pan" [zedId]="col(u, 'ZedId')" [count]="num(u, 'SamePanCount')" /></div>
            }
            @if (col(u, 'UnitSpocName') || col(u, 'UnitSpocMobileNo') || col(u, 'UnitSpocEmailId')) {
              <div class="ad-spoc" data-spoc>
                <span class="ad-sl">{{ 'SPOC' | t: 'staff.allot.dialog.spocLabel' }}</span>
                @if (col(u, 'UnitSpocName')) { <span class="ad-sp"><svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="8" r="4" /><path d="M4 21c0-4 4-6 8-6s8 2 8 6" /></svg>{{ col(u, 'UnitSpocName') }}</span> }
                @if (col(u, 'UnitSpocMobileNo')) { <span class="ad-sp"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M5 4h4l2 5-2.5 1.5a11 11 0 0 0 5 5L15 13l5 2v4a2 2 0 0 1-2 2A16 16 0 0 1 3 6a2 2 0 0 1 2-2" /></svg>{{ col(u, 'UnitSpocMobileNo') }}</span> }
                @if (col(u, 'UnitSpocEmailId')) { <span class="ad-sp"><svg viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="5" width="18" height="14" rx="2" /><path d="M3 7l9 6 9-6" /></svg>{{ col(u, 'UnitSpocEmailId') }}</span> }
              </div>
            }
          </div>
        } @else {
          <div class="ad-units">
            <div class="ad-uh">{{ 'Units ({count})' | t: 'staff.allot.dialog.unitsCountHeading' : { count: units().length } }}</div>
            @for (u of units(); track col(u, 'ZedId') + col(u, 'Certification')) {
              <div class="ad-ur"><b>{{ col(u, 'ZedId') }}</b><span>{{ col(u, 'PUnitName') }}</span><small>{{ levelName(col(u, 'Certification')) }}</small></div>
            }
          </div>
        }

        <div class="ad-step">
          <span class="ad-n" aria-hidden="true">1</span><b id="adSelectLabel">{{ stepLabel() }}</b>
          @if (!loading()) {
            <span class="ad-count" [class.none]="!okCount()" data-note>{{ '{count} can be allotted' | t: 'staff.allot.dialog.canCount' : { count: okCount() } }}</span>
          }
        </div>
        @if (!loading() && !okCount()) {
          <!-- 2026-12-12 (the user: "If there is no PO located, why you are showing in this?"): no list, the reason instead. -->
          <div class="ad-empty" data-empty>
            <b>{{ noneText() }}</b>
            {{ agencies().length
              ? (consultancy ? ('None of the COs that cover this unit has a purchase order with cases left. Add or extend a purchase order in Expenditure → Purchase orders, then open this panel again.' | t: 'staff.allot.dialog.empty.coPoDetail')
                : ('None of the agencies that cover this unit has a purchase order with cases left. Add or extend a purchase order in Expenditure → Purchase orders, then open this panel again.' | t: 'staff.allot.dialog.empty.poDetail'))
              : (consultancy ? ('No active CO covers the state, sector and level of this unit.' | t: 'staff.allot.dialog.empty.coCoverDetail')
                : ('No active agency covers the state, sector and level of this unit.' | t: 'staff.allot.dialog.empty.coverDetail')) }}
          </div>
        } @else {
          <div class="ad-dd" #dd>
            <button type="button" class="ad-box" [class.open]="menuOpen()" aria-haspopup="listbox" [attr.aria-expanded]="menuOpen()" aria-labelledby="adSelectLabel"
                    [disabled]="loading()" (click)="toggleMenu()" data-select>
              @if (picked(); as a) { <span class="ad-val"><b>{{ a.userName }}</b> <small>{{ a.userId }}</small></span> }
              @else { <span class="ad-ph">{{ loading() ? ('Loading…' | t: 'staff.allot.dialog.loading.text') : selectLabel() }}</span> }
              <svg viewBox="0 0 24 24" aria-hidden="true"><path [attr.d]="menuOpen() ? 'M6 15l6-6 6 6' : 'M6 9l6 6 6-6'" /></svg>
            </button>
            @if (menuOpen()) {
              <div class="ad-menu" data-menu>
                <div class="ad-q">
                  <svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="11" cy="11" r="7" /><path d="M20 20l-3.5-3.5" /></svg>
                  <input #adSearch id="adSearch" type="search" class="form-control" maxlength="60" autocomplete="off" role="combobox" aria-controls="adItems" aria-expanded="true"
                         [placeholder]="consultancy ? ('Search CO name or ID' | t: 'staff.allot.dialog.searchCoPlaceholder') : ('Search agency name or ID' | t: 'staff.allot.dialog.searchAgencyPlaceholder')"
                         [ngModel]="q()" (ngModelChange)="search($event)" (keydown)="menuKey($event)" />
                </div>
                <div class="ad-items" id="adItems" role="listbox" [attr.aria-labelledby]="'adSelectLabel'">
                  @for (a of open(); track a.userId; let i = $index) {
                    <div class="ad-it" role="option" [class.hi]="i === active()" [class.sel]="choice() === a.userId" [attr.aria-selected]="choice() === a.userId"
                         (click)="pick(a)" (mouseenter)="active.set(i)" data-option>
                      @let n = parts(a.userName); @let d = parts(a.userId);
                      <span class="ad-name"><b>{{ n[0] }}<mark>{{ n[1] }}</mark>{{ n[2] }}</b>
                        <small>{{ d[0] }}<mark>{{ d[1] }}</mark>{{ d[2] }}@if (isCurrent(a)) { · {{ current() }} }</small></span>
                      @if (units().length > 1) {
                        <span class="chip" [class.is-good]="a.takes === units().length" [class.is-warn]="a.takes < units().length">{{ 'May take {count} of {total}' | t: 'staff.allot.dialog.chip.mayTake' : { count: a.takes, total: units().length } }}</span>
                      } @else if (a.poLeft !== null) {
                        <span class="chip" [class.is-warn]="a.poLeft <= 10" [class.is-good]="a.poLeft > 10">{{ 'PO: {count} left' | t: 'staff.allot.dialog.chip.poLeft' : { count: a.poLeft } }}</span>
                      }
                    </div>
                  } @empty {
                    <p class="ad-mute ad-none">{{ consultancy ? ('No CO matches.' | t: 'staff.allot.dialog.noMatchCo') : ('No agency matches.' | t: 'staff.allot.dialog.noMatchAgency') }}</p>
                  }
                </div>
                <div class="ad-cnt">{{ q().trim() ? ('{count} of {total} match' | t: 'staff.allot.dialog.matchCount' : { count: open().length, total: okCount() })
                  : (consultancy ? ('{total} COs' | t: 'staff.allot.dialog.coCount' : { total: okCount() }) : ('{total} agencies' | t: 'staff.allot.dialog.agencyCount' : { total: okCount() })) }}</div>
              </div>
            }
          </div>
          @if (!loading() && hiddenCount()) {
            <p class="ad-hint" data-hidden-note>{{ consultancy ? ('COs without a purchase order for this level are not listed.' | t: 'staff.allot.dialog.hiddenCoNote')
              : ('Agencies without a purchase order for this level are not listed.' | t: 'staff.allot.dialog.hiddenNote') }}</p>
          }
          @if (picked(); as a) {
            <div class="ad-chosen" data-chosen>
              <div class="ad-ctop"><b>{{ a.userName }}</b>
                @if (units().length > 1) { <span class="chip" [class.is-good]="a.takes === units().length" [class.is-warn]="a.takes < units().length">{{ 'May take {count} of {total}' | t: 'staff.allot.dialog.chip.mayTake' : { count: a.takes, total: units().length } }}</span> }
                @else if (a.poLeft !== null) { <span class="chip" [class.is-warn]="a.poLeft <= 10" [class.is-good]="a.poLeft > 10">{{ 'PO: {count} cases left' | t: 'staff.allot.dialog.chip.poCasesLeft' : { count: a.poLeft } }}</span> }
              </div>
              <div class="ad-csub">{{ a.userId }}@if (isCurrent(a)) { · {{ current() }} }@if (units().length > 1 && a.poLeft !== null) { · {{ 'PO: {count} cases left' | t: 'staff.allot.dialog.chip.poCasesLeft' : { count: a.poLeft } }} }</div>
              <ul class="ad-next">
                @if (units().length > 1) {
                  @if (a.takes < units().length) { <li>{{ '{count} units are allotted. The others stay in the list, and the result shows why.' | t: 'staff.allot.dialog.next.partial' : { count: a.takes } }}</li> }
                  @else { <li>{{ 'All {count} units are allotted.' | t: 'staff.allot.dialog.next.all' : { count: a.takes } }}</li> }
                } @else {
                  <li>{{ consultancy ? ('The CO SPOC gets an e-mail.' | t: 'staff.allot.dialog.next.coMail') : ('The agency SPOC gets an e-mail.' | t: 'staff.allot.dialog.next.mail') }}</li>
                  <li>{{ consultancy ? ('The unit moves to the allotment list of the CO.' | t: 'staff.allot.dialog.next.coList') : ('The unit moves to the allotment list of the agency.' | t: 'staff.allot.dialog.next.list') }}</li>
                }
              </ul>
            </div>
          }
        }
        @if (error()) { <div class="alert alert-danger mt-3" role="alert">{{ error() }}</div> }
      }
      <div drawer-foot class="ad-foot">
        @if (results()) {
          <button type="button" class="btn btn-primary ms-auto" (click)="closed.emit()">{{ 'Close' | t: 'staff.allot.dialog.closeButton' }}</button>
        } @else {
          <small class="ad-mute">{{ consultancy ? ('The CO SPOC is told by e-mail.' | t: 'staff.allot.dialog.coMailNote') : ('The agency SPOC is told by e-mail.' | t: 'staff.allot.dialog.agencyMailNote') }}</small>
          <button type="button" class="btn ad-cancel" (click)="close()">{{ 'Cancel' | t: 'staff.allot.dialog.cancelButton' }}</button>
          <button type="button" class="btn btn-primary" [disabled]="busy() || loading() || !picked()" (click)="allot()">{{ allotLabel() }}</button>
        }
      </div>
    </zed-side-drawer>
  `,
  // 2026-12-12 (approved allot-panel-2026-12-12.html).
  styles: `
    .ad-unit { border: 1px solid #dfe9ea; border-radius: 12px; overflow: hidden; background: #fff; }
    .ad-top { padding: 14px 16px 12px; background: linear-gradient(180deg, var(--zt-tint-2), #fff); }
    .ad-uname { display: block; font-size: 15.5px; color: var(--zt-ink); overflow-wrap: anywhere; }
    .ad-tags { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; margin-top: 8px; }
    .ad-tag { padding: 2px 10px; border-radius: 11px; font-size: 12px; font-weight: 600; background: #e8f1f1; color: var(--zt-dark); overflow-wrap: anywhere; }
    .ad-tid { background: var(--zt-dark, #1f5c61); color: #fff; }
    .ad-mode { background: #e8eefb; color: #2f4f9a; }
    .ad-facts { display: grid; grid-template-columns: repeat(auto-fit, minmax(110px, 1fr)); border-top: 1px solid #dfe9ea; }
    .ad-facts > div { padding: 9px 12px; border-right: 1px solid #dfe9ea; }
    .ad-facts > div:last-child { border-right: 0; }
    .ad-facts span { display: block; font-size: 11px; font-weight: 700; letter-spacing: .3px; text-transform: uppercase; color: #5f6f70; }
    .ad-facts b { display: block; font-size: 13px; color: var(--zt-ink); overflow-wrap: anywhere; }
    .ad-facts b.ad-late { display: inline-block; padding: 0 6px; border-radius: 4px; background: #fdf1dc; color: #a85d05; }
    .ad-pan { padding: 8px 16px; border-top: 1px solid #dfe9ea; }
    .ad-spoc { padding: 10px 16px 12px; border-top: 1px solid #dfe9ea; font-size: 13px; }
    .ad-sl { display: block; font-size: 11px; font-weight: 700; letter-spacing: .3px; text-transform: uppercase; color: #5f6f70; }
    .ad-sp { display: flex; align-items: flex-start; gap: 8px; margin-top: 5px; color: var(--zt-ink); overflow-wrap: anywhere; }
    .ad-sp svg { flex: none; width: 15px; height: 15px; margin-top: 2px; fill: none; stroke: var(--zt-dark, #1f5c61); stroke-width: 2; stroke-linecap: round; stroke-linejoin: round; }
    .ad-units { border: 1px solid #dfe9ea; border-radius: 12px; overflow: hidden; }
    .ad-uh { padding: 9px 14px; background: var(--zt-dark, #1f5c61); color: #fff; font-size: 12px; font-weight: 700; letter-spacing: .4px; text-transform: uppercase; }
    .ad-ur { display: flex; align-items: center; gap: 10px; padding: 8px 14px; border-top: 1px solid #eef3f3; font-size: 13px; }
    .ad-ur b { flex: none; color: var(--zt-dark); }
    .ad-ur span { flex: 1; min-width: 0; overflow-wrap: anywhere; }
    .ad-ur small { flex: none; font-size: 12px; color: #5f6f70; }
    .ad-step { display: flex; align-items: center; gap: 10px; margin: 20px 0 8px; }
    .ad-n { flex: none; width: 22px; height: 22px; border-radius: 50%; display: grid; place-items: center; background: var(--zt-dark, #1f5c61); color: #fff; font-size: 12px; font-weight: 700; }
    .ad-step b { font-size: 14px; color: var(--zt-ink); }
    .ad-count { margin-left: auto; padding: 2px 10px; border-radius: 11px; font-size: 12px; font-weight: 600; background: #e3f4ea; color: #1f7a45; }
    .ad-count.none { background: #fbe7e5; color: #a8372c; }
    .ad-empty { padding: 14px 16px; border: 1px solid #f0d49a; border-radius: 12px; background: #fff8e8; font-size: 13px; color: #3d4a4b; }
    .ad-empty b { display: block; margin-bottom: 4px; color: #7a4f05; }
    .ad-dd { position: relative; }
    .ad-box { width: 100%; min-height: 46px; display: flex; align-items: center; gap: 10px; padding: 8px 12px; border: 1px solid #cfdcdd; border-radius: 9px; background: #fff; text-align: left; color: var(--zt-ink); }
    .ad-box.open { border-color: var(--zt-dark, #1f5c61); box-shadow: 0 0 0 3px rgba(31, 92, 97, .15); }
    .ad-box svg { flex: none; width: 16px; fill: none; stroke: #3d5559; stroke-width: 2; stroke-linecap: round; }
    .ad-ph { flex: 1; color: #6f8487; }
    .ad-val { flex: 1; min-width: 0; overflow-wrap: anywhere; }
    .ad-val small { margin-left: 8px; color: #6f8487; font-size: 12px; }
    .ad-menu { margin-top: 6px; background: #fff; border: 1px solid #cfdcdd; border-radius: 10px; box-shadow: 0 12px 28px rgba(16, 61, 64, .18); overflow: hidden; }
    .ad-q { position: relative; padding: 10px; border-bottom: 1px solid #e3ecec; }
    .ad-q svg { position: absolute; left: 22px; top: 50%; width: 16px; transform: translateY(-50%); fill: none; stroke: #6f8487; stroke-width: 2; stroke-linecap: round; }
    .ad-q input { padding-left: 36px; background-image: none !important; }
    .ad-items { max-height: min(300px, 42vh); overflow: auto; }
    .ad-it { display: flex; align-items: center; gap: 10px; padding: 10px 14px; border-bottom: 1px solid #eef3f3; cursor: pointer; }
    .ad-it.hi { background: var(--zt-tint); }
    .ad-it.sel { background: var(--zt-tint); }
    .ad-it mark { padding: 0; background: #fff1c2; color: inherit; }
    .ad-it mark:empty { display: none; }
    .ad-name { flex: 1; min-width: 0; }
    .ad-name b, .ad-name small { display: block; overflow-wrap: anywhere; }
    .ad-name b { color: var(--zt-ink, #173f44); font-weight: 600; }
    .ad-name small { color: #5f6f70; font-size: 12px; }
    .ad-none { margin: 0; padding: 12px 14px; }
    .ad-cnt { padding: 7px 14px; border-top: 1px solid #e3ecec; background: var(--zt-pale); font-size: 12px; color: #6f8487; }
    .ad-hint { margin: 8px 0 0; font-size: 12.5px; color: #5f6f70; }
    .ad-chosen { margin-top: 12px; padding: 12px 14px; border: 2px solid var(--zt-dark, #1f5c61); border-radius: 12px; background: var(--zt-tint-2); font-size: 13px; overflow-wrap: anywhere; }
    .ad-ctop { display: flex; align-items: center; gap: 10px; }
    .ad-ctop b { flex: 1; min-width: 0; font-size: 14.5px; color: var(--zt-ink); }
    .ad-csub { margin-top: 2px; font-size: 12.5px; color: #5f6f70; }
    .ad-next { margin: 8px 0 0; padding-left: 18px; font-size: 12.5px; color: #3d5559; }
    .ad-mute { color: #6f8487; }
    .chip { flex: none; padding: 3px 10px; border-radius: 11px; font-size: 12px; font-weight: 600; }
    .chip.is-good { background: #e3f4ea; color: #1f7a45; }
    .chip.is-warn { background: #fdf1dc; color: #7a4f05; }
    .chip.is-bad { background: #fbe7e5; color: #a8372c; }
    .ad-sum { font-weight: 700; }
    .ad-res { list-style: none; margin: 0 0 18px; padding: 0; font-size: 13px; }
    .ad-res li { padding: 6px 0; border-bottom: 1px solid #eef3f3; }
    .ad-res small { display: block; overflow-wrap: anywhere; color: #5f6f70; font-size: 12px; }
    .ad-res li::before { content: '✓ '; color: #1e8a4c; font-weight: 700; }
    .ad-res li.no::before { content: '✕ '; color: #c0392b; }
    .ad-res li.no small { color: #c0392b; }
    .ad-foot { display: flex; flex-wrap: wrap; align-items: center; gap: 12px; width: 100%; }
    .ad-foot small { flex: 1 1 0; min-width: 120px; font-size: 12px; }
    .ad-foot .btn { min-height: 40px; padding: 0 22px; font-weight: 700; }
    .ad-foot .ad-cancel { background: #fff; border: 1px solid #b9cccd; color: var(--zt-ink); }
  `,
})
export class AllotDialog {
  /** The units to allot (one, or several for a bulk allotment). */
  readonly units = input.required<Row[]>();
  /** 2026-12-11: the unit's stage on the list ("Desktop done · remote assessor to be allotted"), shown with its current agency. */
  readonly stage = input('');
  /** Some units were allotted (the page reloads its list); the panel may stay open with the per-unit results. */
  readonly changed = output<number>();
  readonly closed = output<void>();

  private readonly api = inject(AssessmentApi);
  private readonly http = inject(HttpClient);
  private readonly toast = inject(ToastService);
  protected readonly consultancy = inject(ASSESSMENT_SYSTEM) === 'consultancy';
  private readonly surveillance = inject(ASSESSMENT_SYSTEM) === 'surveillance';
  protected readonly col = text;
  protected readonly num = num;
  protected readonly place = place;
  protected readonly levelName = levelName;

  protected readonly agencies = signal<Choice[]>([]);
  protected readonly q = signal('');
  protected readonly choice = signal('');
  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly results = signal<BulkResult[] | null>(null);
  protected readonly one = computed(() => (this.units().length === 1 ? this.units()[0] : null));
  /** The unit's current agency / CO (one unit already allotted), '' otherwise. */
  private readonly currentId = computed(() => text(this.one(), 'CertificationBodyUserId').trim().toUpperCase());

  protected readonly title = computed(() => {
    const re = !!this.currentId();
    if (this.consultancy) return re ? t('staff.allot.dialog.consultancyReallotTitle', 'Re-allot consultancy') : t('staff.allot.dialog.consultancyTitle', 'Allot consultancy');
    if (this.surveillance) return re ? t('staff.allot.dialog.surveillanceReallotTitle', 'Re-allot surveillance') : t('staff.allot.dialog.surveillanceTitle', 'Allot surveillance');
    return re ? t('staff.allot.dialog.reallotTitle', 'Re-allot assessment') : t('staff.allot.dialog.title', 'Allot assessment');
  });
  protected readonly subtitle = computed(() => {
    const u = this.one();
    if (!u) return t('staff.allot.dialog.selected.text', '{count} units selected', { count: this.units().length });
    if (!this.currentId()) return '';
    const who = `${text(u, 'AgencyName') || text(u, 'CertificationBodyUserId')} (${text(u, 'CertificationBodyUserId')})`;
    const line = this.consultancy ? t('staff.allot.dialog.currentCo', 'Current CO: {name}', { name: who }) : t('staff.allot.dialog.currentAgency', 'Current agency: {name}', { name: who });
    return this.stage() ? `${line} · ${this.stage()}` : line;
  });
  protected readonly current = computed(() => this.consultancy ? t('staff.allot.dialog.currentCoTag', 'current CO') : t('staff.allot.dialog.currentAgencyTag', 'current agency'));
  /** 2026-12-11 (the user: a drop-down with search, headed "Select agency", for 50+ agencies). */
  protected readonly selectLabel = computed(() => this.consultancy ? t('staff.allot.dialog.selectCoLabel', 'Select CO') : t('staff.allot.dialog.selectAgencyLabel', 'Select agency'));
  protected readonly menuOpen = signal(false);
  /** The highlighted row of the open list (arrow keys / mouse), an index into open(). */
  protected readonly active = signal(0);
  protected readonly picked = computed(() => this.agencies().find((a) => a.userId === this.choice() && a.takes > 0) ?? null);
  private readonly dd = viewChild<ElementRef<HTMLElement>>('dd');
  private readonly searchBox = viewChild<ElementRef<HTMLInputElement>>('adSearch');
  /** No agency may take the unit(s). */
  protected readonly noneText = computed(() => {
    const many = this.units().length > 1;
    if (this.consultancy) return many ? t('staff.allot.dialog.empty.noCoMany', 'No CO may take these units.') : t('staff.allot.dialog.empty.noCo', 'No CO may take this unit.');
    return many ? t('staff.allot.dialog.empty.noAgencyMany', 'No agency may take these units.') : t('staff.allot.dialog.empty.noAgency', 'No agency may take this unit.');
  });
  private readonly matching = computed(() => {
    const q = this.q().trim().toLowerCase();
    return q ? this.agencies().filter((a) => (a.userName + ' ' + a.userId).toLowerCase().includes(q)) : this.agencies();
  });
  /** The agencies that may take at least one of the units. */
  protected readonly open = computed(() => this.matching().filter((a) => a.takes > 0));
  /** 2026-12-12: how many agencies / COs may take the unit(s); those that may not (no PO, or a used-up one) are not listed. */
  protected readonly okCount = computed(() => this.agencies().filter((a) => a.takes > 0).length);
  protected readonly hiddenCount = computed(() => this.agencies().length - this.okCount());
  protected readonly stepLabel = computed(() => this.consultancy ? t('staff.allot.dialog.chooseCo', 'Choose CO') : t('staff.allot.dialog.chooseAgency', 'Choose agency'));
  protected readonly allotLabel = computed(() => {
    const a = this.agencies().find((x) => x.userId === this.choice());
    if (a) return t('staff.allot.dialog.allotToButton', 'Allot to {name}', { name: a.userName });
    return this.consultancy ? t('staff.allot.dialog.allotCoButton', 'Allot to CO') : t('staff.allot.dialog.allotAgencyButton', 'Allot to agency');
  });

  constructor() {
    effect(() => {
      const units = this.units();
      untracked(() => void this.loadAgencies(units));
    });
  }

  @HostListener('document:keydown.escape')
  protected escape(): void {
    if (this.menuOpen()) this.menuOpen.set(false);
    else this.close();
  }

  /** A click outside the drop-down closes its list. */
  @HostListener('document:click', ['$event'])
  protected outside(e: Event): void {
    if (this.menuOpen() && !this.dd()?.nativeElement.contains(e.target as Node)) this.menuOpen.set(false);
  }

  protected toggleMenu(): void {
    if (this.menuOpen()) {
      this.menuOpen.set(false);
      return;
    }
    this.q.set('');
    const i = this.open().findIndex((a) => a.userId === this.choice());
    this.active.set(Math.max(0, i));
    this.menuOpen.set(true);
    setTimeout(() => {
      const box = this.searchBox()?.nativeElement;
      box?.focus();
      // The list opens in the panel's flow: bring all of it into view above the panel's footer.
      box?.closest('[data-menu]')?.scrollIntoView?.({ block: 'nearest' });
    });
  }

  protected search(v: string): void {
    this.q.set(v);
    this.active.set(0);
  }

  protected pick(a: Choice): void {
    if (a.takes <= 0) return;
    this.choice.set(a.userId);
    this.error.set('');
    this.menuOpen.set(false);
  }

  /** Arrow keys move through the agencies that can be allotted, Enter picks, Esc closes (the document listener). */
  protected menuKey(e: KeyboardEvent): void {
    const n = this.open().length;
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      if (n) this.active.set((this.active() + (e.key === 'ArrowDown' ? 1 : n - 1)) % n);
    } else if (e.key === 'Enter') {
      e.preventDefault();
      const a = this.open()[this.active()];
      if (a) this.pick(a);
    }
  }

  /** [before, match, after] of a name for the search highlight. */
  protected parts(v: string): [string, string, string] {
    const q = this.q().trim().toLowerCase();
    const i = q ? v.toLowerCase().indexOf(q) : -1;
    return i < 0 ? [v, '', ''] : [v.slice(0, i), v.slice(i, i + q.length), v.slice(i + q.length)];
  }

  protected close(): void {
    if (!this.busy()) this.closed.emit();
  }

  protected flow(u: Row): string {
    return flowLabel(u['AssessmentFlow']);
  }

  protected isCurrent(a: Choice): boolean {
    return !!this.currentId() && a.userId.trim().toUpperCase() === this.currentId();
  }

  protected readonly dayCount = dayCount;

  /** 2026-12-12: "Allotted on" (re-allotment) or "Paid on", its date and the days waited since; null without the date. */
  protected fact(u: Row): { label: string; date: string; wait: number | null } | null {
    const field = this.currentId() ? 'AllottedOn' : 'PaidOn';
    const date = shortDate(u[field]);
    if (!date) return null;
    const d = daysUntil(u[field]);
    const label = field === 'AllottedOn' ? t('staff.allot.dialog.fact.allottedOn', 'Allotted on') : t('staff.allot.dialog.fact.paidOn', 'Paid on');
    return { label, date, wait: d === null ? null : Math.max(0, -d) };
  }

  protected count(r: BulkResult[], allotted: boolean): number {
    return r.filter((x) => x.allotted === allotted).length;
  }

  private async loadAgencies(units: Row[]): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      const lists = await Promise.all(units.map((u) => firstValueFrom(this.api.agencies(text(u, 'ZedId'), text(u, 'Certification')))));
      const all = new Map<string, Choice>();
      for (const list of lists) {
        for (const p of list) {
          const key = p.userId.toUpperCase();
          const c = all.get(key) ?? { userId: p.userId, userName: p.userName, takes: 0, stopped: false, poMessage: null, poLeft: null };
          if (p.poStopped) {
            c.stopped = true;
            c.poMessage = p.poMessage ?? null;
          } else c.takes++;
          if (p.poLeft !== null && p.poLeft !== undefined) c.poLeft = c.poLeft === null ? p.poLeft : Math.min(c.poLeft, p.poLeft);
          all.set(key, c);
        }
      }
      this.agencies.set([...all.values()].sort((a, b) => b.takes - a.takes || a.userName.localeCompare(b.userName)));
      this.choice.set('');
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected async allot(): Promise<void> {
    const agency = this.agencies().find((a) => a.userId === this.choice() && a.takes > 0);
    if (!agency) {
      this.error.set(t('staff.allot.dialog.selectError', 'Please select valid data.'));
      return;
    }
    const units = this.units();
    this.busy.set(true);
    this.error.set('');
    try {
      if (units.length === 1) {
        const u = units[0];
        await firstValueFrom(this.api.allotToAgency(text(u, 'ZedId'), text(u, 'Certification'), agency.userId));
        this.toast.success(t('staff.allot.toast.allotted', '{zedId} allotted', { zedId: text(u, 'ZedId') }), t('staff.allot.toast.allottedTo', 'To {name}.', { name: agency.userName }));
        this.changed.emit(1);
        this.closed.emit();
        return;
      }
      const res = await firstValueFrom(this.http.post<BulkResponse>('/api/staff/assessment/allot/bulk', {
        units: units.map((u) => ({ zedId: text(u, 'ZedId'), certification: text(u, 'Certification') })),
        agencyUserId: agency.userId,
      }));
      if (res.allotted > 0) this.changed.emit(res.allotted);
      if (res.refused === 0) {
        this.toast.success(t('staff.allot.toast.bulkAllotted', '{count} units allotted', { count: res.allotted }), t('staff.allot.toast.allottedTo', 'To {name}.', { name: agency.userName }));
        this.closed.emit();
      } else {
        this.results.set(res.results);
      }
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}

// ---------------------------------------------------------------- the page

type Tab = 'allot' | 'reallot';

/** 2026-12-11: the stages of status(), in the Status filter's order. */
const STAGE_ORDER = ['waiting', 'rejected', 'assessorRejected', 'assessorToAccept', 'accepted', 'remoteToAllot', 'siteToAllot', 'desktopDoneRemote', 'desktopDoneSite', 'pending'] as const;
type StageKey = (typeof STAGE_ORDER)[number];

/**
 * Master admin: allot MSMEs to assessment agencies. Port of Views/Assessment/Allot.cshtml
 * (Assessment/GetList, GetCb, AllotCb). Profile and site-assessment pages still open on the current portal.
 * Consultancy ("Allot Consultancy"): paid milestones go to Consultant Organisations (Silver/Gold, Milestone column).
 * Surveillance ("Allot Surveillance"): Surveillance No and the auto-allotment date. Neither old page linked the
 * assessment details from here.
 * <p>2026-11-17 (approved staff-09): "To allot" / "To re-allot" tabs with counts (the old ALLOT/RE-ALLOT filter; the
 * header bell opens them with ?type=ALLOT|REALLOT), a Waiting column from the payment date sorted oldest first, district and
 * state instead of the address, the row's other actions in its menu, and bulk allotment: tick units, "Allot N units", one
 * agency in the pop-up.</p>
 * <p>2026-11-18 (the user: staff pages 'not aligned with SVG files'): as staff-09, no Refresh in the title row (the list reloads
 * after each allotment) and no "Show" label before the tabs; the search with its icon on the left and the drop-downs at the
 * design's fixed widths; the level as a medal. The "Suggested agency" column is not shown: the list has no suggestion or open
 * load per agency (the pop-up lists the agencies that may take the unit).</p>
 */
@Component({
  selector: 'zed-staff-allot',
  imports: [FormsModule, PagerComponent, PageHead, ChipFilter, RowMenu, AllotDialog, LevelMedal, TextPipe, PersonLink, SamePanCount, AllotListStyle],
  host: { class: 'list-v2 d-block' },
  template: `
    <zed-page-head [crumbs]="crumbs()" [title]="title()" [subtitle]="subtitle()" />

    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }

    <div class="al-tabs">
      <zed-chip-filter [label]="'Show' | t: 'staff.allot.filter.show'" [chips]="chips()" [value]="tab()" (valueChange)="setTab($any($event))" />
      <button type="button" class="btn btn-link al-sort" (click)="newestFirst.set(!newestFirst())">{{ newestFirst() ? ('Newest first' | t: 'staff.allot.sort.newestButton') : ('Oldest first' | t: 'staff.allot.sort.oldestButton') }}</button>
    </div>

    <div class="zed-card al-filters" [class.al-m]="consultancy" [class.al-s]="!consultancy && tab() === 'reallot'">
      <div class="al-q">
        <svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="11" cy="11" r="7" /><path d="M20 20l-3.5-3.5" /></svg>
        <input type="search" id="allotSearch" class="form-control" maxlength="50" [placeholder]="emails.placeholder(('Search ZED ID, unit or SPOC' | t: 'staff.allot.search.placeholder'), ('Search ZED ID, unit, SPOC or e-mail' | t: 'staff.allot.search.placeholderWithEmail'))" [attr.aria-label]="emails.placeholder(('Search ZED ID, unit or SPOC' | t: 'staff.allot.search.placeholder'), ('Search ZED ID, unit, SPOC or e-mail' | t: 'staff.allot.search.placeholderWithEmail'))"
               [ngModel]="search()" (ngModelChange)="search.set($event)" />
      </div>
      <select class="form-select" id="allotState" [attr.aria-label]="'State' | t: 'staff.allot.filter.stateAria'" [(ngModel)]="filter.state" (ngModelChange)="load()">
        <option value="">{{ 'All states' | t: 'staff.allot.filter.allStatesLabel' }}</option>
        @for (s of states; track s[0]) { <option [value]="s[0]">{{ s[1] }}</option> }
      </select>
      <select class="form-select" id="allotLevel" [attr.aria-label]="consultancy ? ('Level' | t: 'staff.allot.filter.consultancy.levelAria') : ('Certification Level' | t: 'staff.allot.filter.levelAria')" [(ngModel)]="filter.certification" (ngModelChange)="load()">
        <option value="">{{ 'All levels' | t: 'staff.allot.filter.allLevelsLabel' }}</option>
        @for (l of levels(); track l) { <option [value]="l">{{ levelName(l) }}</option> }
      </select>
      @if (consultancy) {
        <select class="form-select" id="allotMilestone" [attr.aria-label]="'Milestone' | t: 'staff.allot.filter.milestoneAria'" [ngModel]="milestone()" (ngModelChange)="setMilestone($event)">
          <option value="">{{ 'All milestones' | t: 'staff.allot.filter.allMilestonesLabel' }}</option>
          @for (m of milestones; track m) { <option [value]="m">{{ 'Milestone {number}' | t: 'staff.allot.filter.milestoneOption' : { number: m } }}</option> }
        </select>
      }
      <select class="form-select" id="allotSize" [attr.aria-label]="'MSME Size' | t: 'staff.allot.filter.sizeAria'" [(ngModel)]="filter.size" (ngModelChange)="load()">
        <option value="">{{ 'All sizes' | t: 'staff.allot.filter.allSizesLabel' }}</option>
        <option value="Micro">{{ 'Micro' | t: 'staff.allot.filter.microLabel' }}</option>
        <option value="Small">{{ 'Small' | t: 'staff.allot.filter.smallLabel' }}</option>
        <option value="Medium">{{ 'Medium' | t: 'staff.allot.filter.mediumLabel' }}</option>
      </select>
      <select class="form-select" id="allotGender" [attr.aria-label]="'Gender' | t: 'staff.allot.filter.genderAria'" [(ngModel)]="filter.gender" (ngModelChange)="load()">
        <option value="">{{ 'All genders' | t: 'staff.allot.filter.allGendersLabel' }}</option>
        <option value="male">{{ 'Male' | t: 'staff.allot.filter.maleLabel' }}</option>
        <option value="female">{{ 'Female' | t: 'staff.allot.filter.femaleLabel' }}</option>
        <option value="Others">{{ 'Others' | t: 'staff.allot.filter.othersLabel' }}</option>
      </select>
      <!-- 2026-12-11 (the user): To re-allot by the stage chip under the agency (the stages its rows have). -->
      @if (tab() === 'reallot') {
        <select class="form-select al-st" id="allotStatus" [attr.aria-label]="'Status' | t: 'staff.allot.filter.statusAria'" [ngModel]="stage()" (ngModelChange)="stage.set($event)">
          <option value="">{{ 'All statuses' | t: 'staff.allot.filter.allStatusesLabel' }}</option>
          @for (o of stages(); track o.key) { <option [value]="o.key">{{ o.label }}</option> }
        </select>
      }
    </div>

    @if (picked().length) {
      <div class="al-bar" role="region" [attr.aria-label]="'Selected units' | t: 'staff.allot.selection.aria'">
        <b>{{ picked().length === 1 ? ('{count} unit selected' | t: 'staff.allot.selection.one.text' : { count: 1 }) : ('{count} units selected' | t: 'staff.allot.selection.many.text' : { count: picked().length }) }}</b>
        <button type="button" class="btn al-go" (click)="openAllot(picked())">{{ picked().length === 1 ? ('Allot {count} unit' | t: 'staff.allot.selection.allotOneButton' : { count: 1 }) : ('Allot {count} units' | t: 'staff.allot.selection.allotManyButton' : { count: picked().length }) }}</button>
        <button type="button" class="btn btn-link al-clear" (click)="clearSelection()">{{ 'Clear selection' | t: 'staff.allot.selection.clearButton' }}</button>
      </div>
    }

    <!-- 2026-12-14 (the user approved the design): no Size column; the mode under the level, Waiting under the date; column
         separators; the agency's stage on its own line without words broken in the middle. -->
    <zed-allot-list-style />
    <div class="list-card">
      <div class="table-responsive">
        <table class="table table-zed al-list">
          <thead>
            <tr>
              <th class="al-ck"><input type="checkbox" class="form-check-input" [attr.aria-label]="'Select the units of this page' | t: 'staff.allot.selectPageAria'" [checked]="allOnPage()" (change)="selectPage($any($event.target).checked)" /></th>
              <th>{{ 'Unit' | t: 'staff.allot.column.unit' }}</th>
              <!-- 2026-12-11 (the user, legacy comparison): the unit's SPOC as the old Allot page showed it (name, mobile, e-mail). -->
              <th class="al-spoc">{{ 'SPOC details' | t: 'staff.allot.column.spoc' }}</th>
              <th>{{ consultancy ? ('Level / Milestone' | t: 'staff.allot.column.levelMilestone') : surveillance ? ('Level / Surveillance No' | t: 'staff.allot.column.levelSurveillance') : ('Level' | t: 'staff.allot.column.level') }}</th>
              <!-- 2026-12-10 (the user, approved): To re-allot shows the date of the allotment to the agency / CO, and Waiting counts from it. -->
              <th>{{ tab() === 'allot' ? ('Paid on' | t: 'staff.allot.column.paidOn') : ('Allotted on' | t: 'staff.allot.column.allottedOn') }}</th>
              <th>{{ tab() === 'allot' ? ('Status' | t: 'staff.allot.column.status') : consultancy ? ('CO' | t: 'staff.allot.column.co') : ('Agency' | t: 'staff.allot.column.agency') }}</th>
              @if (tab() === 'reallot') { <th>{{ 'Reason for rejection' | t: 'staff.allot.column.reason' }}</th> }
              <th class="text-end">{{ 'Action' | t: 'staff.allot.column.action' }}</th>
            </tr>
          </thead>
          <tbody>
            @for (s of view.page(); track key(s)) {
              <tr [class.al-on]="isPicked(s)" [class.al-flag]="!!reason(s)">
                <td class="al-ck"><input type="checkbox" class="form-check-input" [attr.aria-label]="'Select {zedId}' | t: 'staff.allot.row.selectAria' : { zedId: col(s, 'ZedId') }" [checked]="isPicked(s)" (change)="toggle(s)" /></td>
                <td class="unit-cell">
                  <b>{{ col(s, 'PUnitName') }}</b>
                  <span class="al-id">{{ col(s, 'ZedId') }}</span>
                  @if (place(s)) {
                    <small class="al-addr" [title]="col(s, 'UnitAddress')"><svg class="al-svg" viewBox="0 0 24 24" aria-hidden="true"><path d="M12 21s-7-6-7-11a7 7 0 0 1 14 0c0 5-7 11-7 11z" /><circle cx="12" cy="10" r="2.5" /></svg>{{ place(s) }}</small>
                  }
                  @if (main && col(s, 'UdyamStatus') === 'Duplicate') { <span class="chip is-warn">{{ 'Duplicate Udyam' | t: 'staff.allot.row.chip.duplicate' }}</span> }
                  <!-- 2026-12-10 (Handholding): the other ZED units of the unit's PAN, as the Consultant Organisation sees them. -->
                  @if (consultancy && num(s, 'SamePanCount') > 0) { <zed-same-pan-count class="al-pan" variant="pan" [zedId]="col(s, 'ZedId')" [count]="num(s, 'SamePanCount')" /> }
                </td>
                <td class="al-spoc" data-spoc-cell>
                  @if (col(s, 'UnitSpocName') || col(s, 'UnitSpocMobileNo') || col(s, 'UnitSpocEmailId')) {
                    @if (col(s, 'UnitSpocName')) { <b>{{ col(s, 'UnitSpocName') }}</b> }
                    @if (col(s, 'UnitSpocMobileNo')) { <span class="al-line"><svg class="al-svg" viewBox="0 0 24 24" aria-hidden="true"><path d="M5 4h4l2 5-2.5 1.5a11 11 0 0 0 5 5L15 13l5 2v4a2 2 0 0 1-2 2A16 16 0 0 1 3 6a2 2 0 0 1 2-2" /></svg>{{ col(s, 'UnitSpocMobileNo') }}</span> }
                    @if (col(s, 'UnitSpocEmailId')) { <span class="al-line al-mail"><svg class="al-svg" viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="5" width="18" height="14" rx="2" /><path d="M3 7l9 6 9-6" /></svg>{{ col(s, 'UnitSpocEmailId') }}</span> }
                  } @else { <span class="al-none">{{ 'Not given' | t: 'staff.allot.row.spocNone' }}</span> }
                </td>
                <td>
                  <zed-level-medal [level]="col(s, 'Certification')" />
                  @if (consultancy) { <small class="sub">{{ 'Milestone {milestone}' | t: 'staff.allot.row.milestoneLabel' : { milestone: col(s, 'NcCount') } }}</small> }
                  @if (surveillance) { <small class="sub">{{ col(s, 'SurveillanceNo') }}</small> }
                  @if (main) { <span class="al-mode" data-mode [title]="'Mode of assessment' | t: 'staff.allot.column.mode'">{{ flow(s) }}</span> }
                </td>
                <td>
                  @if (dateOf(s)) { <span class="al-date">{{ dateOf(s) }}</span> } @else if (tab() === 'reallot') { <span class="al-none">{{ 'Not recorded' | t: 'staff.allot.row.allottedNone' }}</span> }
                  @if (waitDays(s); as w) { <span class="chip al-wait" [class.is-warn]="w.days >= 5 && w.days < 10" [class.is-bad]="w.days >= 10" data-waiting>{{ w.label }}</span> }
                </td>
                @if (tab() === 'allot') {
                  <td><span class="status-badge" [class]="'status-badge ' + status(s).cls">{{ status(s).label }}</span>
                    @if (coAllot(s); as how) { <span class="chip al-how" [class.is-warn]="how.warn" data-testid="co-allot">{{ how.label }}</span> }
                  </td>
                } @else {
                  <!-- 2026-12-10 (the user: "agency section is not looking good", approved): name and ID on one line, one sentence-case stage chip. -->
                  <td class="al-agency">
                    <div class="al-who"><span class="al-name"><zed-person-link [id]="col(s, 'CertificationBodyUserId')" [name]="col(s, 'AgencyName')" [bold]="false" /></span>
                      <small class="al-aid">{{ col(s, 'CertificationBodyUserId') }}</small></div>
                    <span class="al-stage" [attr.data-tone]="status(s).tone" data-stage>
                      <svg class="al-svg" viewBox="0 0 24 24" aria-hidden="true">
                        @switch (status(s).tone) {
                          @case ('good') { <path d="M5 12l5 5 9-10" /> }
                          @case ('bad') { <circle cx="12" cy="12" r="9" /><path d="M15 9l-6 6M9 9l6 6" /> }
                          @case ('warn') { <circle cx="12" cy="12" r="9" /><path d="M12 7v5l3 2" /> }
                          @default { <circle cx="12" cy="12" r="9" /><path d="M12 8h.01M12 11v5" /> }
                        }
                      </svg><span>{{ status(s).label }}</span>
                    </span>
                    @if (coAllot(s); as how) { <span class="chip al-how" [class.is-warn]="how.warn" data-testid="co-allot">{{ how.label }}</span> }
                    @if (surveillance && col(s, 'CertificationBodyUserId') && col(s, 'AutoAllocationDate')) {
                      <small class="sub">{{ 'Auto Alloted on: {date}' | t: 'staff.allot.row.autoAllottedLabel' : { date: col(s, 'AutoAllocationDate') } }}</small>
                    }
                  </td>
                  <td class="al-reason">
                    <!-- 2026-12-11: or the desktop assessor's reason (zedv3 ZEDM000033: it was blank). -->
                    @if (reason(s); as reason) {
                      <div [class.clamp-3]="!more.has(key(s))" [title]="reason">{{ reason }}</div>
                      @if (reason.length > 120) {
                        <button type="button" class="btn btn-link btn-sm p-0" (click)="more.toggle(key(s))">{{ more.has(key(s)) ? ('less' | t: 'staff.allot.row.lessButton') : ('more' | t: 'staff.allot.row.moreButton') }}</button>
                      }
                    }
                    <!-- 2026-11-19 (rejection reasons, approved): the agency's optional remarks under the reason it picked. -->
                    @if (col(s, 'ReasonForRejection') && col(s, 'RejectionRemarks'); as remarks) { <small class="al-remarks">{{ remarks }}</small> }
                  </td>
                }
                <td class="text-end text-nowrap">
                  <button type="button" class="btn btn-primary al-act" [class.re-allot]="reAllot(s)" (click)="openAllot([s])">{{ reAllot(s) ? ('Re-allot' | t: 'staff.allot.row.reallotButton') : ('Allot' | t: 'staff.allot.row.allotButton') }}</button>
                  <zed-row-menu [items]="menu(s)" [label]="'More actions for {zedId}' | t: 'staff.allot.row.menuAria' : { zedId: col(s, 'ZedId') }" (picked)="act(s, $event)" />
                </td>
              </tr>
            } @empty {
              <tr><td [attr.colspan]="columns()" style="padding: 0"><div class="no-data">{{ loading() ? ('Loading…' | t: 'staff.allot.loading.text') : tab() === 'allot' ? ('No unit is waiting for allotment.' | t: 'staff.allot.empty.allot') : ('No unit to re-allot.' | t: 'staff.allot.empty.reallot') }}</div></td></tr>
            }
          </tbody>
        </table>
      </div>
      <zed-pager [pager]="view" [sizes]="[10, 20, 50, 100]" />
    </div>

    @if (dialog(); as units) {
      <zed-allot-dialog [units]="units" [stage]="units.length === 1 && tab() === 'reallot' ? status(units[0]).label : ''" (changed)="allotted()" (closed)="dialog.set(null)" />
    }
  `,
  styles: `
    .al-tabs { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px; margin-bottom: 12px; }
    .al-how { display: inline-block; margin: 4px 0 0 6px; }
    .al-sort { font-weight: 600; color: var(--zt-dark, #1f5c61); text-decoration: none; padding: 0; }
    .al-tabs ::ng-deep .cf-label { display: none; }
    .al-filters { display: grid; grid-template-columns: 320px 190px 170px 150px 150px; gap: 12px; padding: 12px 14px; margin-bottom: 12px; }
    .al-filters.al-m { grid-template-columns: repeat(5, minmax(0, 1fr)); } .al-m .al-q { grid-column: 1 / -1; }
    /* 2026-12-11: To re-allot adds the Status drop-down, wide enough for its longest stage. */
    /* 2026-12-13 (UI audit): the search on its own row there (squeezed to 180px, its placeholder was cut at every width). */
    .al-filters.al-s { grid-template-columns: 160px 140px 120px 130px minmax(0, 375px); } .al-s .al-q { grid-column: 1 / -1; }
    .al-q { position: relative; }
    .al-q svg { position: absolute; left: 12px; top: 50%; width: 16px; transform: translateY(-50%); fill: none; stroke: #6f8487; stroke-width: 2; }
    .al-q input { padding-left: 36px; background-image: none !important; }
    .al-bar { display: flex; flex-wrap: wrap; align-items: center; gap: 14px; padding: 10px 16px; margin-bottom: 12px; border-radius: 12px;
      background: var(--zt-dark, #1f5c61); color: #fff; }
    .al-go { background: #a8e0b8; color: var(--zt-ink, #173f44); font-weight: 700; border: 0; padding: 7px 26px; }
    .al-go:hover { background: #bfe9c9; }
    .al-clear { margin-left: auto; color: #fff; text-decoration: none; font-weight: 600; }
    .al-ck { width: 40px; }
    .al-ck .form-check-input { width: 18px; height: 18px; margin: 0; }
    tr.al-on > td { background: var(--zt-tint-2); }
    /* 2026-12-16: a light tint, not a coloured stripe on the left (no accent lines). */ tr.al-flag > td { background: #fdf3f1; }
    .unit-cell { min-width: 200px; }
    .al-spoc { min-width: 150px; max-width: 200px; font-size: 13px; line-height: 1.45; }
    .al-spoc b, .al-spoc span { display: block; overflow-wrap: anywhere; } .al-spoc b { font-weight: 600; color: var(--zt-ink); } .al-spoc .al-mail { color: #4d6467; }
    .al-pan { display: flex; margin-top: 4px; }
    .al-reason { min-width: 160px; max-width: 260px; white-space: pre-wrap; }
    /* 2026-12-07 (the user: "fit in one page"): the agency's stage wraps under its name, so the row with its Re-allot button
       fits the card (on one line it pushed the table past it). */
    .al-agency { width: 230px; max-width: 230px; }
    .al-who { display: flex; flex-wrap: wrap; align-items: baseline; gap: 2px 6px; }
    .al-name { font-size: 13.5px; font-weight: 600; overflow-wrap: anywhere; }
    .al-name ::ng-deep .zpl-btn { text-decoration: none; }
    .al-name ::ng-deep .zpl-btn:hover, .al-name ::ng-deep .zpl-btn:focus-visible { text-decoration: underline; }
    .al-aid { font-size: 11.5px; color: #6f8487; }
    .al-none { font-size: 12px; color: #6f8487; }
    .al-remarks { display: block; margin-top: 4px; font-size: 12px; color: #6f8487; overflow-wrap: break-word; }
    td .status-badge { margin-top: 4px; }
    td .chip { margin-top: 4px; }
    .al-act { min-width: 82px; margin-right: 6px; font-weight: 600; }
    .al-act.re-allot { background: #fff1d6; border-color: #fff1d6; color: #7a4700; }
    .al-act.re-allot:hover { background: #ffe6b5; border-color: #ffe6b5; }
    @media (max-width: 1199.98px) { .al-filters, .al-filters.al-m, .al-filters.al-s { grid-template-columns: repeat(2, minmax(0, 1fr)); } .al-q, .al-st { grid-column: 1 / -1; } }
  `,
})
export class AllotPage {
  private readonly api = inject(AssessmentApi);
  private readonly newTab = inject(NewTab);
  private readonly attention = inject(AttentionService);
  protected readonly legacy = useLegacyPortal();
  private readonly loginScope = inject(LoginScopeService);
  /** 2026-12-12: a scoped login's own states only (a getter: STATES fills in place). */
  protected get states() { return STATES.filter((s) => this.loginScope.allowsState(s[0])); }
  protected readonly col = text;
  protected readonly num = num;
  protected readonly n = num;
  protected readonly place = place;
  private readonly system = inject(ASSESSMENT_SYSTEM);
  protected readonly main = this.system === 'main';
  protected readonly consultancy = this.system === 'consultancy';
  protected readonly surveillance = this.system === 'surveillance';
  protected readonly title = computed(() => this.consultancy ? t('staff.allot.consultancyTitle', 'Allot Consultancy')
    : this.surveillance ? t('staff.allot.surveillanceTitle', 'Allot Surveillance') : t('staff.allot.title', 'Allot Assessment'));
  protected readonly crumbs = computed(() => staffCrumbs({ label: this.title() }));
  protected readonly subtitle = computed(() => this.consultancy
    ? t('staff.allot.consultancy.sub', 'Allot the paid milestones of the MSMEs to Consultant Organisations, or re-allot them.')
    : this.surveillance ? t('staff.allot.surveillance.sub', 'Allot the surveillance assessments to assessment agencies, or re-allot the rejected and overdue ones.')
    : t('staff.allot.sub', 'Allot units to assessment agencies, or re-allot the rejected and overdue ones.'));
  /** Consultancy: the handholding levels; else every level (Administration → Certification Levels, the Admin's too; 2026-11-08). */
  protected readonly levels = computed(() => (this.consultancy ? [...HANDHOLDING_LEVEL_CODES] : levelCodes()).filter((l) => this.loginScope.allowsLevel(l)));
  protected readonly levelName = levelName;

  /** The API's filters (the list loads both tabs at once: ALLOT/RE-ALLOT is the tab). */
  protected filter: Required<Omit<ListFilter, 'allotmentType'>> = { state: '', certification: '', size: '', gender: '' };
  protected readonly rows = signal<Row[]>([]);
  protected readonly tab = signal<Tab>('allot');
  protected readonly search = signal('');
  /** 2026-12-10: the unit's registered e-mail too, for the Master Admin, operation admins and dashboard logins (unit-email-search.ts). */
  protected readonly emails = new UnitEmailMatch(() => this.search());
  /**
   * 2026-12-10 (the user, Allot Consultancy: "Please provide milestone-wise filters"): Consultancy, the milestone chosen ('' every
   * one; the rows' NcCount). The list is read whole, so it filters here, both tabs and their counts.
   */
  protected readonly milestone = signal('');
  protected readonly milestones = ['1', '2', '3'];
  private readonly inMilestone = (r: Row) => !this.milestone() || text(r, 'NcCount') === this.milestone();
  /** 2026-12-11 (the user): To re-allot's Status filter, a stage key of status() ('' every one). */
  protected readonly stage = signal('');
  protected readonly newestFirst = signal(false);
  private readonly selected = signal<ReadonlySet<string>>(new Set());
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly dialog = signal<Row[] | null>(null);
  protected readonly more = new Expanded();
  protected readonly key = (s: Row) => text(s, 'ZedId') + '|' + text(s, 'Certification');
  private request = 0;

  /** As the procedure's ALLOT / RE-ALLOT: re-allot once an agency was given the record. */
  private readonly hasAgency = (s: Row) => !!text(s, 'CertificationBodyUserId');
  protected readonly chips = computed(() => [
    { key: 'allot', label: t('staff.allot.chip.allot', 'To allot'), count: this.rows().filter((r) => !this.hasAgency(r) && this.inMilestone(r)).length },
    { key: 'reallot', label: t('staff.allot.chip.reallot', 'To re-allot'), count: this.rows().filter((r) => this.hasAgency(r) && this.inMilestone(r)).length },
  ]);
  /** The tab's rows matching the search box (any value, as the old search), by payment date (no date last). */
  protected readonly shown = computed(() => {
    const reallot = this.tab() === 'reallot';
    const q = this.search().trim().toLowerCase();
    const stage = reallot ? this.stage() : '';
    const list = this.rows().filter((r) => this.hasAgency(r) === reallot && this.inMilestone(r) && (!stage || this.status(r).key === stage) &&
      (!q || Object.values(r).some((v) => v !== null && v !== undefined && String(v).toLowerCase().includes(q)) || this.emails.matches(r)));
    const dir = this.newestFirst() ? -1 : 1;
    const at = (r: Row) => toDate(r[reallot ? 'AllottedOn' : 'PaidOn'])?.getTime() ?? null;
    return list.sort((a, b) => {
      const x = at(a), y = at(b);
      return x === y ? 0 : x === null ? 1 : y === null ? -1 : (x - y) * dir;
    });
  });
  /** The stages of the To re-allot rows (in the milestone chosen), in status() order, for the Status filter. */
  protected readonly stages = computed(() => {
    const seen = new Map<string, string>();
    for (const r of this.rows()) if (this.hasAgency(r) && this.inMilestone(r)) { const s = this.status(r); seen.set(s.key, s.label); }
    return STAGE_ORDER.filter((k) => seen.has(k)).map((key) => ({ key, label: seen.get(key)! }));
  });
  /** The table's columns (the empty row spans them). */
  protected readonly columns = computed(() => 7 + (this.tab() === 'reallot' ? 1 : 0));
  protected readonly view = new PagedView(() => this.shown(), 10);
  protected readonly picked = computed(() => this.shown().filter((r) => this.selected().has(this.key(r))));
  protected readonly allOnPage = computed(() => {
    const page = this.view.page();
    return page.length > 0 && page.every((r) => this.selected().has(this.key(r)));
  });

  constructor() {
    // The header bell opens a tab: ?type=ALLOT or ?type=REALLOT.
    const type = inject(ActivatedRoute).snapshot.queryParamMap.get('type')?.toUpperCase();
    if (type === 'REALLOT') this.tab.set('reallot');
    void this.load();
  }

  async load(keepPage = false): Promise<void> {
    const request = ++this.request;
    const page = this.view.pageNo();
    this.loading.set(true);
    this.error.set('');
    try {
      const res = await firstValueFrom(this.api.allotList(this.filter));
      if (request !== this.request) return;
      this.rows.set(res.rows ?? []);
      this.fitStage();
      const keys = new Set(this.rows().map(this.key));
      this.selected.update((s) => new Set([...s].filter((k) => keys.has(k))));
      if (keepPage) this.view.goTo(page);
    } catch (err) {
      if (request === this.request) this.error.set(apiErrorMessage(err));
    } finally {
      if (request === this.request) this.loading.set(false);
    }
  }

  /**
   * 2026-12-12 (the user: "Only the respective fields should be visible from the above one"): the Status list holds the statuses of the
   * rows for the filters above it (state, level, milestone, ...); a status no longer listed is cleared.
   */
  private fitStage(): void {
    if (this.stage() && !this.stages().some((o) => o.key === this.stage())) this.stage.set('');
  }

  protected setMilestone(value: string): void {
    this.milestone.set(value ?? '');
    this.fitStage();
  }

  protected setTab(tab: Tab): void {
    this.tab.set(tab);
    this.stage.set('');
    this.clearSelection();
  }

  protected isPicked(s: Row): boolean {
    return this.selected().has(this.key(s));
  }

  protected toggle(s: Row): void {
    const k = this.key(s);
    this.selected.update((set) => {
      const next = new Set(set);
      if (next.has(k)) next.delete(k);
      else if (next.size < BULK_LIMIT) next.add(k);
      return next;
    });
  }

  protected selectPage(on: boolean): void {
    const keys = this.view.page().map(this.key);
    this.selected.update((set) => {
      const next = new Set(set);
      for (const k of keys) {
        if (!on) next.delete(k);
        else if (next.size < BULK_LIMIT) next.add(k);
      }
      return next;
    });
  }

  protected clearSelection(): void {
    this.selected.set(new Set());
  }

  /** 2026-12-10 (approved): To allot: the payment date; To re-allot: the date of the allotment to the current agency / CO. */
  private dateField(): 'PaidOn' | 'AllottedOn' {
    return this.tab() === 'reallot' ? 'AllottedOn' : 'PaidOn';
  }

  protected dateOf(s: Row): string {
    return shortDate(s[this.dateField()]);
  }

  protected waitDays(s: Row): { days: number; label: string } | null {
    const d = daysUntil(s[this.dateField()]);
    if (d === null) return null;
    const days = Math.max(0, -d);
    return { days, label: dayCount(days) };
  }

  /** "Re-allot" as the old RE-ALLOT button: rejected, no answer within the level's acceptance window, given to an agency (Consultancy: or a consultant). */
  protected reAllot(s: Row): boolean {
    return !!(text(s, 'ReasonForRejection') || text(s, 'TimeDuration') || text(s, 'CertificationBodyUserId') ||
      (this.consultancy && text(s, 'DesktopAssessorId')));
  }

  /** 2026-12-11: the case's flow ("Desktop + Remote"), main only. */
  protected flow(s: Row): string {
    return flowLabel(s['AssessmentFlow']);
  }

  /** The agency's reason, else (2026-12-11, zedv3 ZEDM000033) its desktop assessor's. */
  protected reason(s: Row): string {
    return text(s, 'ReasonForRejection') || text(s, 'DesktopReasonForRejection');
  }

  /**
   * The row's stage. 2026-12-10 (the user, approved): sentence-case chips in tones by stage on To re-allot (amber: waiting for the
   * agency / CO; blue: an assessor to be allotted; green: desktop done or accepted; red: rejected); To allot keeps its status badge.
   * <p>2026-12-11 (the user): a rejection comes before "Accepted": a case whose desktop assessor turned it down (DesktopReasonForRejection,
   * its assessor kept) said "Accepted by the agency" (zedv3 ZEDM000033), as did one rejected at the site step with its desktop
   * assessor. The key is the Status filter's.</p>
   */
  protected status(s: Row): { key: StageKey; label: string; cls: string; tone: 'warn' | 'info' | 'good' | 'bad' } {
    if (!text(s, 'CertificationBodyUserId')) return { key: 'pending', label: t('staff.allot.status.pendingLabel', 'Allotment Pending'), cls: 'is-pending', tone: 'warn' };
    const co = this.consultancy;
    // 2026-12-02 (zedv3 ZEDM000005): the desktop assessment is done and approved; the agency has not yet allotted the visit's assessor.
    if (text(s, 'SitePending') === 'Remote')
      return { key: 'desktopDoneRemote', label: t('staff.allot.stage.desktopDoneRemote', 'Desktop done · remote assessor to be allotted'), cls: 'is-info', tone: 'good' };
    if (text(s, 'SitePending'))
      return { key: 'desktopDoneSite', label: t('staff.allot.stage.desktopDoneSite', 'Desktop done · site assessor to be allotted'), cls: 'is-info', tone: 'good' };
    if (text(s, 'ReasonForRejection'))
      return { key: 'rejected', label: co ? t('staff.allot.stage.rejectedCo', 'Rejected by the CO') : t('staff.allot.stage.rejectedAgency', 'Rejected by the agency'), cls: 'is-rejected', tone: 'bad' };
    if (text(s, 'DesktopReasonForRejection'))
      return { key: 'assessorRejected', label: co ? t('staff.allot.stage.rejectedConsultant', 'Rejected by the consultant') : t('staff.allot.stage.rejectedAssessor', 'Rejected by the desktop assessor'), cls: 'is-rejected', tone: 'bad' };
    // 2026-12-14 (the user, ZEDM000041): the agency gave it to an assessor who has not accepted it yet; it stays here, to re-allot,
    // until the assessor accepts (then Assessment Monitoring).
    if (text(s, 'DesktopAssessorId') && !co && !['true', '1'].includes(String(s['DesktopAccepted'] ?? '').toLowerCase()))
      return { key: 'assessorToAccept', label: t('staff.allot.stage.assessorToAccept', 'Assessor yet to accept'), cls: 'is-info', tone: 'warn' };
    if (text(s, 'DesktopAssessorId'))
      return { key: 'accepted', label: co ? t('staff.allot.stage.acceptedCo', 'Accepted by the CO') : t('staff.allot.stage.acceptedAgency', 'Accepted by the agency'), cls: 'is-success', tone: 'good' };
    // 2026-11-26 (the user): an Onsite / Remote only unit is with its agency, which has not yet allotted the visit's assessor.
    if (text(s, 'DesktopSkipped') === 'Remote')
      return { key: 'remoteToAllot', label: t('staff.allot.stage.remoteToAllot', 'Remote assessor to be allotted'), cls: 'is-info', tone: 'info' };
    if (text(s, 'DesktopSkipped'))
      return { key: 'siteToAllot', label: t('staff.allot.stage.siteToAllot', 'Site assessor to be allotted'), cls: 'is-info', tone: 'info' };
    return { key: 'waiting', label: co ? t('staff.allot.stage.waitingCo', 'Waiting for the CO to accept') : t('staff.allot.stage.waitingAgency', 'Waiting for the agency to accept'), cls: 'is-info', tone: 'warn' };
  }

  /**
   * 2026-11-21 (the product owner's milestone 1 rule): how the milestone got its Consultant Organisation, or why it waits
   * (CoAllotType): chosen by the unit at payment, round robin, or no eligible organisation (then the Master Admin allots).
   */
  protected coAllot(s: Row): { label: string; warn: boolean } | null {
    if (!this.consultancy) return null;
    const allotted = !!text(s, 'CertificationBodyUserId');
    switch (text(s, 'CoAllotType')) {
      case 'Chosen': return allotted ? { label: t('staff.allot.row.chip.coChosen', 'Chosen by the unit'), warn: false } : null;
      case 'RoundRobin': return allotted ? { label: t('staff.allot.row.chip.coRoundRobin', 'Round robin'), warn: false } : null;
      case 'NoEligible': return allotted ? null : { label: t('staff.allot.row.chip.coNoEligible', 'No eligible organisation'), warn: true };
      default: return null;
    }
  }

  protected menu(s: Row): RowMenuItem[] {
    const items: RowMenuItem[] = [{ key: 'profile', label: t('staff.allot.menu.profileLabel', 'View MSME profile'), icon: 'people' }];
    // Only main's old page linked the assessment details from here.
    if (this.main) items.push({ key: 'details', label: t('staff.allot.menu.detailsLabel', 'Assessment details'), icon: 'eye' });
    return items;
  }

  /** Where a menu item goes. */
  href(s: Row, key: string): string {
    if (key === 'profile') return '/' + this.legacy.profile(text(s, 'ZedId'));
    const page = num(s, 'CertificationStatus') > 7 ? 'sa-details' : 'da-details';
    return `/staff/assessment/${page}/${encodeURIComponent(text(s, 'ZedId'))}/${encodeURIComponent(text(s, 'Certification'))}`;
  }

  protected act(s: Row, key: string): void {
    this.newTab.open(this.href(s, key));
  }

  protected openAllot(units: Row[]): void {
    if (units.length) this.dialog.set([...units]);
  }

  protected allotted(): void {
    this.clearSelection();
    void this.attention.refresh().catch(() => undefined);
    void this.load(true);
  }
}
