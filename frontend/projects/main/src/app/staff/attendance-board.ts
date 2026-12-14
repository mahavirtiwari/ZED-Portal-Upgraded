import { Component, computed, input, output, signal } from '@angular/core';
import { TextPipe, t } from '../content/page-text';
import { PunchFace } from './punch-face';
import { distanceM, distanceText, hoursText } from './case-overview/case-overview';

type Row = Record<string, unknown>;

/** A punch-in or punch-out of a pair: its time, selfie, face check and place. */
export interface BoardPunch {
  time: string;
  photo: string;
  face: string;
  score: unknown;
  attempts: unknown;
  retakes: number;
  mismatch: boolean;
  place: { lat: number; lng: number; url: string } | null;
  distance: string;
  far: boolean;
}
export interface BoardPair { no: number; in: BoardPunch; out: BoardPunch; minutes: number; timed: boolean }
export interface BoardDay { key: string; label: string; minutes: number; pairs: BoardPair[] }
export interface BoardPerson { id: string; name: string; type: string; reference: string; initials: string; days: BoardDay[]; minutes: number; mismatches: number }
export interface BoardMismatch { name: string; day: string; kind: 'in' | 'out'; time: string; retakes: number }

/** A place more than this far from the unit location shows its distance in amber (2026-12-11 design). */
export const FAR_M = 500;

const s = (r: Row | null | undefined, k: string) => String(r?.[k] ?? '').trim();
const n = (r: Row | null | undefined, k: string) => Number(s(r, k));

/** A pair's minutes: both punches recorded and a duration that is not negative (as the old pages). */
function pairMinutes(a: Row): number | null {
  if (s(a, 'NoOfMinutes') === '' || !Number.isFinite(n(a, 'NoOfMinutes')) || n(a, 'NoOfMinutes') < 0 || n(a, 'NoOfHours') < 0) return null;
  return (n(a, 'NoOfHours') || 0) * 60 + (n(a, 'NoOfMinutes') || 0);
}

/** A face check that flags the punch: a mismatch, or (2026-12-14) a selfie that was not live (a photo of a screen or a print). */
const flagged = (status: string) => status === 'Mismatch' || status === 'NotLive';

/** How many selfies of these attendance rows the face check flagged (Admin and Master Admin get the check). */
export function faceMismatchCount(rows: Row[] | null | undefined): number {
  return (rows ?? []).reduce((c, a) => c + (flagged(s(a, 'LoginFaceStatus')) ? 1 : 0) + (flagged(s(a, 'LogoutFaceStatus')) ? 1 : 0), 0);
}

/**
 * 2026-12-11 (the user, approved design "Attendance v2", then "please do the same in other modules also"): the Attendance tab of
 * the site details, remote assessment and handholding milestone pages. A summary (total hours, days, punch pairs, people, selfie
 * mismatches), one card per assessor / consultant with their total, the punches grouped by day with the day's total, each pair's
 * punch-in → punch-out with time, selfie, face check, latitude / longitude and the distance from the unit location, and the time of
 * the pair. A selfie the face check did not match is red, with the registered photo beside it, counted in the summary and named in
 * a banner. With more than one person a bar at the end gives the total of all and each one's.
 */
@Component({
  selector: 'zed-attendance-board',
  imports: [TextPipe, PunchFace],
  template: `
    @let b = board();
    @if (b.mismatches.length) {
      <div class="ab-banner" role="alert" data-attendance-mismatch>
        <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 3 2 21h20L12 3zm0 6v5m0 3v.01" /></svg>
        <div>
          <b>{{ mismatchTitle(b.mismatches.length) }}</b>
          @for (m of b.mismatches; track $index) {
            <span class="ab-banner-line">{{ mismatchLine(m) }}@if (m.retakes) { {{ '({count} retakes)' | t: 'staff.attendance.mismatch.retakes' : { count: m.retakes } }} }</span>
          }
        </div>
      </div>
    }
    @if (milestones()) {
      <!-- 2026-12-14 (the user chose option B): handholding attendance by milestone. One card per milestone with each
           consultant's hours and days; the chosen milestone's days below, every consultant's punch pairs of a day in one table. -->
      @let v = msView();
      <div class="abm-cards" role="group" [attr.aria-label]="'Attendance' | t: 'staff.attendance.milestonesAria'">
        @for (m of v.milestones; track m.no) {
          <button type="button" class="abm-card" [class.on]="m.no === v.shown" [attr.aria-pressed]="m.no === v.shown" [attr.data-attendance-milestone]="m.no" (click)="picked.set(m.no)">
            <span class="abm-ct"><b>{{ 'Milestone {n}' | t: 'staff.attendance.milestone' : { n: m.no } }}</b>@if (m.started) { <span>{{ hours(m.minutes) }}</span> }</span>
            @for (p of m.people; track p.name) {
              <span class="abm-pr"><span>{{ p.name }} <small>{{ p.lead ? ('Lead' | t: 'staff.attendance.leadShort') : ('Co' | t: 'staff.attendance.coShort') }}</small></span><span>{{ hours(p.minutes) }} · {{ p.days }} {{ dayWord(p.days).toLowerCase() }}</span></span>
            } @empty { <span class="abm-none">{{ 'Not started' | t: 'staff.attendance.notStarted' }}</span> }
          </button>
        }
      </div>
      @for (d of v.days; track d.key) {
        <section class="abm-day" data-attendance-day>
          <div class="abm-dh"><span>{{ d.label }}</span><span data-attendance-day-total>{{ hours(d.minutes) }}</span></div>
          <div class="table-responsive">
            <table class="table table-zed abm-table">
              <thead><tr>
                <th>{{ 'Consultant' | t: 'staff.attendance.col.consultant' }}</th>
                <th>{{ 'Punch-in' | t: 'staff.attendance.punchIn' }}</th>
                <th>{{ 'Punch-out' | t: 'staff.attendance.punchOut' }}</th>
                <th class="abm-h">{{ 'Hours' | t: 'staff.attendance.col.hours' }}</th>
              </tr></thead>
              <tbody>
                @for (e of d.entries; track $index) {
                  <tr [class.abm-flag]="e.pair.in.mismatch || e.pair.out.mismatch" data-attendance-row>
                    <td>
                      <span class="abm-who">{{ e.person.name }} <small>{{ e.person.id }}</small></span>
                      <span [class]="'uv-chip ' + (e.lead ? 'info' : 'plain')" data-attendance-role>{{ e.lead ? ('Lead consultant' | t: 'staff.attendance.leadRole') : ('Co-consultant' | t: 'staff.attendance.coRole') }}</span>
                    </td>
                    @for (side of [{ k: 'in', x: e.pair.in }, { k: 'out', x: e.pair.out }]; track side.k) {
                      <td [class.abm-mis]="side.x.mismatch" [attr.data-punch]="side.k">
                        <div class="abm-punch">
                          @if (side.x.photo) {
                            <button type="button" class="abm-pic" (click)="image.emit(side.x.photo)"><img [src]="side.x.photo" [alt]="side.k === 'in' ? ('Punch-in selfie' | t: 'staff.attendance.inSelfieAlt') : ('Punch-out selfie' | t: 'staff.attendance.outSelfieAlt')" />@if (side.x.mismatch && e.person.reference) { <em>{{ 'Selfie' | t: 'staff.attendance.selfieTag' }}</em> }</button>
                          }
                          @if (side.x.mismatch && e.person.reference) {
                            <!-- 2026-12-15 (the user: "not able to distinguish, which one is registered"): each picture named under it. -->
                            <button type="button" class="abm-pic" (click)="image.emit(e.person.reference)"><img [src]="e.person.reference" [alt]="'Registered photo' | t: 'staff.attendance.referenceAlt'" /><em>{{ 'Registered' | t: 'staff.attendance.referenceTag' }}</em></button>
                          }
                          <div>
                            <div class="abm-tm">
                              @if (side.x.time) { {{ side.x.time }} } @else { <span class="uv-chip warn">{{ side.k === 'in' ? ('Not punched in' | t: 'staff.attendance.notIn') : ('No punch-out' | t: 'staff.attendance.noOut') }}</span> }
                              <zed-punch-face [status]="side.x.face" [score]="side.x.score" [attempts]="side.x.attempts" [selfieUrl]="side.x.photo" [referenceUrl]="e.person.reference"
                                              [subtitle]="e.person.name + ' · ' + d.label + ' · ' + side.x.time" />
                            </div>
                            @if (side.x.place; as pl) {
                              <div class="abm-ll" data-latlng>@if (side.x.distance) { <span [class.ab-far]="side.x.far">{{ '{distance} from the unit' | t: 'staff.attendance.fromUnit' : { distance: side.x.distance } }}</span> · }<a [href]="pl.url" target="_blank" rel="noopener">{{ 'Map' | t: 'staff.attendance.map' }}</a></div>
                            }
                          </div>
                        </div>
                      </td>
                    }
                    <td class="abm-h" data-attendance-pair-time>{{ e.pair.timed ? hours(e.pair.minutes) : '-' }}</td>
                  </tr>
                }
                <tr class="abm-tot"><td colspan="3">{{ '{day} total' | t: 'staff.attendance.dayTotal' : { day: d.short } }}</td><td class="abm-h">{{ hours(d.minutes) }}</td></tr>
              </tbody>
            </table>
          </div>
        </section>
      } @empty {
        <p class="ab-empty" data-attendance-empty>{{ 'No attendance recorded for this milestone yet.' | t: 'staff.attendance.milestoneEmpty' }}</p>
      }
    } @else {
    @if (b.people.length) {
        <div class="ab-sum" data-attendance-summary>
          <div class="ab-big"><b data-attendance-sum-total>{{ hours(b.minutes) }}</b><small>{{ totalLabel(b.people.length) }}</small></div>
          <div><b>{{ b.days }}</b><small>{{ dayWord(b.days) }}</small></div>
          <div><b>{{ b.pairs }}</b><small>{{ 'Punch-in / punch-out pairs' | t: 'staff.attendance.sum.pairs' }}</small></div>
          <div><b>{{ b.people.length }}</b><small>{{ peopleWord(b.people.length) }}</small></div>
          @if (b.faceShown) {
            <div [class.ab-bad]="b.mismatches.length" data-attendance-sum-mismatch><b>{{ b.mismatches.length }}</b><small>{{ 'Selfie mismatches' | t: 'staff.attendance.sum.mismatches' }}</small></div>
          }
        </div>
      }
      @for (p of b.people; track p.id) {
        <section class="ab-card" data-attendance-person>
          <div class="ab-head">
            @if (p.reference) {
              <button type="button" class="ab-av" (click)="image.emit(p.reference)"><img [src]="p.reference" [alt]="'Registered photo' | t: 'staff.attendance.referenceAlt'" /></button>
            } @else { <span class="ab-av">{{ p.initials }}</span> }
            <div class="ab-who"><h3>{{ p.name }}</h3><small>{{ p.id }}@if (p.type) { · {{ p.type }} }</small></div>
            <div class="ab-tot">
              <div><b data-attendance-person-total>{{ hours(p.minutes) }}</b><small>{{ 'Total hours' | t: 'staff.attendance.sum.total' }}</small></div>
              @if (p.days.length) { <div><b>{{ p.days.length }}</b><small>{{ dayWord(p.days.length) }}</small></div> }
              @if (p.mismatches) { <div class="ab-mm"><b>{{ p.mismatches }}</b><small>{{ 'Mismatch' | t: 'staff.attendance.personMismatch' }}</small></div> }
            </div>
          </div>
          @for (d of p.days; track d.key) {
            <div class="ab-day" data-attendance-day>{{ d.label }}<span>{{ hours(d.minutes) }}</span></div>
            @for (r of d.pairs; track r.no) {
              <div class="ab-pair" [class.ab-flag]="r.in.mismatch || r.out.mismatch" data-attendance-row>
                <span class="ab-no">{{ 'Pair {n}' | t: 'staff.attendance.pair' : { n: r.no } }}</span>
                @for (side of [{ k: 'in', x: r.in }, { k: 'out', x: r.out }]; track side.k) {
                  @if (side.k === 'out') { <span class="ab-arr" aria-hidden="true">→</span> }
                  <div class="ab-punch" [class.ab-mis]="side.x.mismatch" [attr.data-punch]="side.k">
                    <span class="ab-pics">
                      @if (side.x.mismatch && p.reference) {
                        <button type="button" (click)="image.emit(p.reference)"><img [src]="p.reference" [alt]="'Registered photo' | t: 'staff.attendance.referenceAlt'" /><em>{{ 'Registered' | t: 'staff.attendance.referenceTag' }}</em></button>
                      }
                      @if (side.x.photo) {
                        <button type="button" (click)="image.emit(side.x.photo)"><img [src]="side.x.photo" [alt]="side.k === 'in' ? ('Punch-in selfie' | t: 'staff.attendance.inSelfieAlt') : ('Punch-out selfie' | t: 'staff.attendance.outSelfieAlt')" />@if (side.x.mismatch) { <em>{{ 'Selfie' | t: 'staff.attendance.selfieTag' }}</em> }</button>
                      }
                    </span>
                    <div class="ab-info">
                      <div class="ab-k">{{ side.k === 'in' ? ('Punch-in' | t: 'staff.attendance.punchIn') : ('Punch-out' | t: 'staff.attendance.punchOut') }}</div>
                      <div class="ab-tm">
                        @if (side.x.time) { {{ side.x.time }} } @else { <span class="ab-none">{{ side.k === 'in' ? ('Not punched in' | t: 'staff.attendance.notIn') : ('Not punched out' | t: 'staff.attendance.notOut') }}</span> }
                        <zed-punch-face [status]="side.x.face" [score]="side.x.score" [attempts]="side.x.attempts" [selfieUrl]="side.x.photo" [referenceUrl]="p.reference"
                                        [subtitle]="p.name + ' · ' + d.label + ' · ' + side.x.time" />
                        @if (side.x.mismatch && side.x.retakes) { <span class="ab-retakes">{{ '{count} retakes' | t: 'staff.attendance.retakes' : { count: side.x.retakes } }}</span> }
                      </div>
                      @if (side.x.place; as pl) {
                        <div class="ab-ll" data-latlng>{{ pl.lat }}, {{ pl.lng }}@if (side.x.distance) { · <span [class.ab-far]="side.x.far">{{ '{distance} from the unit' | t: 'staff.attendance.fromUnit' : { distance: side.x.distance } }}</span> }<a [href]="pl.url" target="_blank" rel="noopener">{{ 'Map' | t: 'staff.attendance.map' }}</a></div>
                      }
                    </div>
                  </div>
                }
                <span class="ab-dur" data-attendance-pair-time>{{ r.timed ? hours(r.minutes) : '-' }}</span>
              </div>
            }
          } @empty {
            <p class="ab-empty" data-attendance-empty>{{ 'No attendance recorded yet.' | t: 'staff.attendance.empty' }}</p>
          }
          @if (p.days.length) {
            <div class="ab-foot" data-attendance-total>{{ 'Total hours, {name}' | t: 'staff.attendance.personTotal' : { name: p.name } }}<b>{{ hours(p.minutes) }}</b></div>
          }
        </section>
      } @empty {
        <p class="ab-empty" data-attendance-empty>{{ 'No attendance recorded yet.' | t: 'staff.attendance.empty' }}</p>
      }
      @if (b.people.length > 1) {
        <div class="ab-grand" data-attendance-grand>
          <span>{{ totalLabel(2) }}</span>
          <b>{{ hours(b.minutes) }}</b>
          <small>{{ b.each }}</small>
        </div>
      }
    }
  `,
  styles: `
    :host { display: block; }
    .ab-banner { display: flex; gap: 10px; background: #fbe9e7; border: 1px solid #f0b7ae; color: #8f2c23; border-radius: 10px; padding: 10px 14px; font-size: 13.5px; margin-bottom: 14px; }
    .ab-banner svg { width: 20px; height: 20px; flex: none; fill: none; stroke: #b8392f; stroke-width: 2; }
    .ab-banner b { display: block; color: #b8392f; }
    .ab-banner-line { display: block; }
    .ab-sum { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 12px; margin-bottom: 14px; }
    .ab-sum > div { background: #fff; border: 1px solid #dfe9ea; border-radius: 12px; padding: 12px 16px; }
    .ab-sum b { display: block; font-size: 22px; color: #1b5e63; }
    .ab-sum small { font-size: 12.5px; color: #4d6467; }
    .ab-sum .ab-big { background: #1b5e63; border-color: #1b5e63; }
    .ab-sum .ab-big b, .ab-sum .ab-big small { color: #fff; }
    .ab-sum .ab-bad { background: #fbe9e7; border-color: #f0b7ae; }
    .ab-sum .ab-bad b { color: #b8392f; }
    .ab-card { background: #fff; border: 1px solid #dfe9ea; border-radius: 12px; overflow: hidden; margin-bottom: 14px; }
    .ab-head { display: flex; align-items: center; gap: 12px; padding: 14px 18px; border-bottom: 1px solid #e6eeee; flex-wrap: wrap; }
    .ab-av { width: 44px; height: 44px; border-radius: 50%; background: #e6f2f3; color: #24666b; display: grid; place-items: center; font-weight: 700; flex: none; border: 0; padding: 0; overflow: hidden; }
    .ab-av img { width: 100%; height: 100%; object-fit: cover; }
    .ab-who h3 { margin: 0; font-size: 16px; font-weight: 700; }
    .ab-who small, .ab-tot small { color: #4d6467; font-size: 12.5px; }
    .ab-tot { margin-left: auto; display: flex; gap: 18px; text-align: right; }
    .ab-tot b { display: block; font-size: 18px; color: #1b5e63; }
    .ab-tot .ab-mm b { color: #b8392f; }
    .ab-day { display: flex; gap: 10px; padding: 9px 18px; background: #f4f9f9; border-bottom: 1px solid #e8efef; font-size: 13.5px; font-weight: 700; color: #2f5357; }
    .ab-day span { margin-left: auto; color: #1b6b72; }
    .ab-pair { display: grid; grid-template-columns: 60px minmax(0, 1fr) 24px minmax(0, 1fr) 96px; align-items: center; gap: 12px; padding: 12px 18px; border-bottom: 1px solid #eef3f3; }
    .ab-flag { background: #fff7f6; box-shadow: inset 4px 0 0 #d0473b; }
    .ab-no { font-size: 12.5px; font-weight: 700; color: #4d6467; }
    .ab-punch { display: flex; align-items: center; gap: 12px; min-width: 0; border-radius: 10px; padding: 4px; }
    .ab-mis { background: #fbe9e7; outline: 1.5px solid #e08a80; }
    .ab-pics { display: flex; gap: 4px; flex: none; }
    .ab-pics button { position: relative; border: 0; padding: 0; background: none; }
    .ab-pics img { width: 52px; height: 52px; border-radius: 8px; object-fit: cover; display: block; }
    .abm-pic { display: flex; flex-direction: column; align-items: center; gap: 2px; }
    .abm-pic em { font-style: normal; font-size: 11px; font-weight: 700; color: #2f5357; }
    .ab-pics em { position: absolute; left: 2px; bottom: 2px; font-style: normal; font-size: 11px; font-weight: 700; background: rgba(255, 255, 255, .92); border-radius: 4px; padding: 0 3px; color: #2f5357; }
    .ab-info { min-width: 0; }
    .ab-k { font-size: 11px; font-weight: 700; text-transform: uppercase; letter-spacing: .4px; color: #4d6467; }
    .ab-tm { font-size: 16px; font-weight: 700; display: flex; flex-wrap: wrap; align-items: center; gap: 6px; }
    .ab-none { color: #875300; font-size: 14px; }
    .ab-retakes { font-size: 12px; font-weight: 700; color: #b8392f; }
    .ab-ll { font-size: 12.5px; color: #4d6467; font-variant-numeric: tabular-nums; overflow-wrap: anywhere; }
    .ab-ll a { color: #1b6b72; font-weight: 700; margin-left: 6px; }
    .ab-far { color: #875300; font-weight: 700; }
    .ab-arr { text-align: center; color: #9bb3b5; font-size: 20px; }
    .ab-dur { justify-self: end; background: #e6f2f3; color: #24666b; font-weight: 700; font-size: 14px; padding: 5px 12px; border-radius: 14px; }
    .ab-foot { display: flex; justify-content: flex-end; gap: 10px; align-items: baseline; padding: 10px 18px; background: #f4f9f9; border-top: 1px solid #e8efef; font-size: 14px; font-weight: 700; }
    .ab-foot b { color: #1b5e63; font-size: 16px; }
    .ab-empty { color: #4d6467; padding: 12px 18px; margin: 0; }
    .ab-grand { display: flex; flex-wrap: wrap; align-items: baseline; gap: 4px 16px; background: #1b5e63; color: #fff; border-radius: 12px; padding: 14px 18px; }
    .ab-grand b { font-size: 22px; }
    .ab-grand small { margin-left: auto; font-size: 13px; }
    @media (max-width: 900px) { .ab-pair { grid-template-columns: 1fr; } .ab-arr { display: none; } .ab-dur { justify-self: start; } }
  `,
})
export class AttendanceBoard {
  /** The assessors / consultants (ConsultantId, AssessorName, AssessorType, ReferencePhotoUrl). */
  readonly people = input<Row[]>([]);
  /** Every punch pair of the case (ConsultantId, RowNumber, TimeStamps, Login/Logout Time, PhotoUrl, Location, Face*). */
  readonly rows = input<Row[]>([]);
  /** The unit location, for each punch's distance from it. */
  readonly unit = input<{ lat: number; lng: number } | null>(null);
  /** Handholding: consultants, and the days grouped by milestone too. */
  readonly consultants = input(false);
  readonly milestones = input(false);
  /** The day's date as shown (the milestone page drops the old "12:00 AM"). */
  readonly dateOf = input<(row: Row) => string>((row) => s(row, 'TimeStamps'));
  /** A photo to show large (the page's viewer). */
  readonly image = output<string>();

  protected readonly hours = hoursText;

  protected mismatchTitle(count: number): string {
    return count === 1
      ? t('staff.attendance.mismatch.one', '1 selfie did not match the registered photo')
      : t('staff.attendance.mismatch.many', '{count} selfies did not match the registered photo', { count });
  }
  protected mismatchLine(m: BoardMismatch): string {
    const p = { name: m.name, day: m.day, time: m.time };
    return m.kind === 'in' ? t('staff.attendance.mismatch.lineIn', '{name}, {day}: punch-in at {time}', p) : t('staff.attendance.mismatch.lineOut', '{name}, {day}: punch-out at {time}', p);
  }
  protected totalLabel(people: number): string {
    if (people <= 1) return t('staff.attendance.sum.total', 'Total hours');
    return this.consultants() ? t('staff.attendance.sum.totalAllConsultants', 'Total hours, all consultants') : t('staff.attendance.sum.totalAll', 'Total hours, all assessors');
  }
  protected dayWord(count: number): string {
    return count === 1 ? t('staff.attendance.sum.day', 'Day') : t('staff.attendance.sum.days', 'Days');
  }
  protected peopleWord(count: number): string {
    if (this.consultants()) return count === 1 ? t('staff.attendance.sum.consultant', 'Consultant') : t('staff.attendance.sum.consultants', 'Consultants');
    return count === 1 ? t('staff.attendance.sum.assessor', 'Assessor') : t('staff.attendance.sum.assessors', 'Assessors');
  }

  protected readonly board = computed(() => {
    const rows = this.rows() ?? [];
    const dateOf = this.dateOf();
    const allDays = new Set<string>();
    const mismatches: BoardMismatch[] = [];
    let pairs = 0;
    const people: BoardPerson[] = (this.people() ?? []).map((who) => {
      const id = s(who, 'ConsultantId');
      const name = s(who, 'AssessorName') || id;
      const days: BoardDay[] = [];
      let personMismatches = 0;
      for (const a of rows.filter((r) => s(r, 'ConsultantId').toUpperCase() === id.toUpperCase())) {
        const date = dateOf(a);
        const ms = this.milestones() ? s(a, 'MileStoneNo') : '';
        const key = `${ms}|${s(a, 'RowNumber')}|${date}`;
        allDays.add(`${ms}|${date}`);
        let day = days.find((d) => d.key === key);
        if (!day) {
          const dayLabel = t('staff.attendance.dayLabel', 'Day {number} · {date}', { number: s(a, 'RowNumber') || days.length + 1, date });
          const label = ms ? t('staff.attendance.milestoneDayLabel', 'Milestone {milestone} · {day}', { milestone: ms, day: dayLabel }) : dayLabel;
          days.push((day = { key, label, minutes: 0, pairs: [] }));
        }
        const minutes = pairMinutes(a);
        const pin = this.punch(a, 'Login');
        const pout = this.punch(a, 'Logout');
        day.pairs.push({ no: day.pairs.length + 1, in: pin, out: pout, minutes: minutes ?? 0, timed: minutes !== null });
        day.minutes += minutes ?? 0;
        pairs++;
        for (const [kind, x] of [['in', pin], ['out', pout]] as const) {
          if (!x.mismatch) continue;
          personMismatches++;
          mismatches.push({ name, day: day.label, kind, time: x.time, retakes: x.retakes });
        }
      }
      const parts = name.split(/\s+/).filter(Boolean);
      return {
        id, name, type: s(who, 'AssessorType'), reference: s(who, 'ReferencePhotoUrl'),
        initials: ((parts[0]?.[0] ?? '') + (parts.length > 1 ? parts[parts.length - 1][0] : '')).toUpperCase() || '?',
        days, minutes: days.reduce((m, d) => m + d.minutes, 0), mismatches: personMismatches,
      };
    });
    const minutes = people.reduce((m, p) => m + p.minutes, 0);
    return {
      people, minutes, days: allDays.size, pairs, mismatches,
      faceShown: rows.some((a) => s(a, 'LoginFaceStatus') || s(a, 'LogoutFaceStatus')),
      each: people.map((p) => `${p.name} ${hoursText(p.minutes)}`).join(' · '),
    };
  });

  /** 2026-12-14 (option B): the milestone whose days are shown; by default the latest with attendance. */
  protected readonly picked = signal<number | null>(null);

  protected readonly msView = computed(() => {
    const rows = this.rows() ?? [];
    const dateOf = this.dateOf();
    const people = this.board().people;
    const isLead = (type: string) => !/^\s*co[-\s]?consultant/i.test(type);
    const nos = [...new Set([1, 2, 3, ...rows.map((r) => n(r, 'MileStoneNo')).filter((x) => x > 0)])].sort((a, b) => a - b);
    const ms = (no: number) => rows.filter((r) => n(r, 'MileStoneNo') === no);
    const milestones = nos.map((no) => {
      const mine = ms(no);
      const each = people.map((p) => {
        const theirs = mine.filter((r) => s(r, 'ConsultantId').toUpperCase() === p.id.toUpperCase());
        return { name: p.name, lead: isLead(p.type), rows: theirs.length, minutes: theirs.reduce((m, r) => m + (pairMinutes(r) ?? 0), 0), days: new Set(theirs.map((r) => `${s(r, 'RowNumber')}|${dateOf(r)}`)).size };
      }).filter((p) => p.rows);
      return { no, started: mine.length > 0, minutes: each.reduce((m, p) => m + p.minutes, 0), people: each };
    });
    const picked = this.picked();
    const shown = picked && nos.includes(picked) ? picked : ([...milestones].reverse().find((m) => m.started)?.no ?? 1);
    const days: { key: string; label: string; short: string; minutes: number; entries: { person: BoardPerson; lead: boolean; pair: BoardPair }[] }[] = [];
    for (const p of people) {
      for (const r of ms(shown).filter((x) => s(x, 'ConsultantId').toUpperCase() === p.id.toUpperCase())) {
        const date = dateOf(r);
        const key = `${s(r, 'RowNumber')}|${date}`;
        let day = days.find((d) => d.key === key);
        if (!day) {
          const short = t('staff.attendance.dayShort', 'Day {number}', { number: s(r, 'RowNumber') || days.length + 1 });
          days.push((day = { key, short, label: t('staff.attendance.dayLabel', 'Day {number} · {date}', { number: s(r, 'RowNumber') || days.length + 1, date }), minutes: 0, entries: [] }));
        }
        const minutes = pairMinutes(r);
        const pairNo = day.entries.filter((e) => e.person.id === p.id).length + 1;
        day.entries.push({ person: p, lead: isLead(p.type), pair: { no: pairNo, in: this.punch(r, 'Login'), out: this.punch(r, 'Logout'), minutes: minutes ?? 0, timed: minutes !== null } });
        day.minutes += minutes ?? 0;
      }
    }
    days.sort((x, y) => (Number(x.key.split('|')[0]) || 0) - (Number(y.key.split('|')[0]) || 0));
    return { milestones, shown, days };
  });

  private punch(a: Row, side: 'Login' | 'Logout'): BoardPunch {
    const [lat, lng] = s(a, `${side}Location`).split(',').map((x) => x.trim());
    const la = Number(lat);
    const lo = Number(lng);
    const place = lat && lng && Number.isFinite(la) && Number.isFinite(lo) ? { lat: la, lng: lo, url: `https://www.google.com/maps?q=${la},${lo}` } : null;
    const unit = this.unit();
    const m = place && unit ? distanceM(unit, place) : null;
    const face = s(a, `${side}FaceStatus`);
    const retakes = Number(s(a, `${side}FaceAttempts`));
    return {
      time: s(a, `${side}Time`), photo: s(a, `${side}PhotoUrl`), face, score: a[`${side}FaceScore`], attempts: a[`${side}FaceAttempts`],
      retakes: Number.isFinite(retakes) && retakes > 0 ? retakes : 0, mismatch: flagged(face),
      place, distance: m === null ? '' : distanceText(m), far: m !== null && m > FAR_M,
    };
  }
}
