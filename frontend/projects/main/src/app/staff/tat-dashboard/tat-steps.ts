import { Component, computed, input, output, signal } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { TatJourneyStage, TatStepRow, TatVerdict, tatDays, tatMeter, tatModuleName, tatOwnerName, tatStageId, tatVerdictName } from './tat-dashboard.api';

/** A row of the table: a finished stage, or a journey stage none finished yet. */
interface Row { id: string; module: string; kind: 'status' | 'relation'; key: string; name: string; note: string; row: TatStepRow | null; tatDays: number | null }

/**
 * 2026-12-05 (TAT console views), redesigned 2026-12-15 (approved TAT dashboard v3): completed-step performance — four figures (steps
 * finished, finished in time, finished late, the stage slowest against its TAT) and every stage in journey order (step number and who
 * holds it; the stages none finished yet too), then the relations: finished, late, average against the TAT as a bar with the TAT as a
 * mark, and a verdict chip. A stage's name opens its stage review.
 */
@Component({
  selector: 'zed-tat-steps',
  imports: [TextPipe],
  styleUrls: ['./tat-ui.scss'],
  styles: `.st-wrap { padding: 0 24px 8px; } .vs { width: 170px; min-width: 120px; } .ts-group > td { background: var(--bg); font-size: 14px; font-weight: 700; color: var(--teal); }`,
  template: `
    @let k = totals();
    <div class="tf-strip" data-steps-kpis>
      <div class="tf" data-kpi="finished"><b>{{ k.steps }}</b>
        <span class="lb">{{ 'Steps finished' | t: 'staff.tatDashboard.steps.kpi.finished' }}</span>
        <small>{{ 'Across {count} stages' | t: 'staff.tatDashboard.steps.kpi.across' : { count: k.stages } }}</small>
      </div>
      <div class="tf k-good" data-kpi="within"><b>{{ k.onTime === null ? '–' : k.onTime + '%' }}</b>
        <span class="lb">{{ 'Finished in time' | t: 'staff.tatDashboard.steps.kpi.within' }}</span>
        <small>{{ k.onTime === null ? ('No step with a TAT finished' | t: 'staff.tatDashboard.steps.kpi.noTimed') : ('{within} of {timed} with a TAT' | t: 'staff.tatDashboard.steps.kpi.ofTimed' : { within: k.within, timed: k.within + k.late }) }}</small>
      </div>
      <div class="tf k-bad" [class.hot]="k.late > 0" data-kpi="late"><b>{{ k.late }}</b>
        <span class="lb">{{ 'Finished late' | t: 'staff.tatDashboard.steps.kpi.late' }}</span>
        <small>{{ 'Took longer than their TAT' | t: 'staff.tatDashboard.steps.kpi.lateNote2' }}</small>
      </div>
      <div class="tf k-warn" data-kpi="slowest">
        @if (k.slowest; as w) {
          <b>{{ '{days} d' | t: 'staff.tatDashboard.steps.kpi.d' : { days: days(w.averageDays) } }}</b>
          <span class="lb">{{ 'Slowest against its TAT' | t: 'staff.tatDashboard.steps.kpi.slowest' }}</span>
          <small>{{ '{stage} · TAT {tat} days' | t: 'staff.tatDashboard.steps.kpi.slowestNote' : { stage: w.name, tat: days(w.tatDays) } }}</small>
        } @else {
          <b>–</b><span class="lb">{{ 'Slowest against its TAT' | t: 'staff.tatDashboard.steps.kpi.slowest' }}</span>
          <small>{{ 'No step with a TAT finished' | t: 'staff.tatDashboard.steps.kpi.noTimed' }}</small>
        }
      </div>
    </div>

    <section class="tb" data-steps>
      <div class="tb-h">
        <div><h3>{{ 'How each stage performed' | t: 'staff.tatDashboard.steps.heading2' }}</h3><div class="sub">{{ 'In journey order' | t: 'staff.tatDashboard.steps.sub' }}</div></div>
        <div class="seg" role="group" [attr.aria-label]="'Show' | t: 'staff.tatDashboard.steps.showAria'">
          @for (o of kinds; track o.key) { <button type="button" [class.on]="kind() === o.key" [attr.aria-pressed]="kind() === o.key" (click)="kind.set(o.key)">{{ o.label() }}</button> }
        </div>
      </div>
      @if (groups().length) {
        <div class="table-responsive st-wrap">
          <table class="table table-zed tt">
            <thead><tr>
              <th>{{ 'Stage' | t: 'staff.tatDashboard.steps.column.stage2' }}</th>
              <th class="rt">{{ 'Finished' | t: 'staff.tatDashboard.steps.column.finished' }}</th>
              <th class="rt">{{ 'Late' | t: 'staff.tatDashboard.steps.column.late' }}</th>
              <th class="rt">{{ 'Average' | t: 'staff.tatDashboard.steps.column.averageShort' }}</th>
              <th class="rt">{{ 'TAT' | t: 'staff.tatDashboard.steps.column.tatShort' }}</th>
              <th>{{ 'Average against TAT' | t: 'staff.tatDashboard.steps.column.bar' }}</th>
              <th>{{ 'Verdict' | t: 'staff.tatDashboard.steps.column.verdict' }}</th>
            </tr></thead>
            <tbody>
              @for (g of groups(); track g.module) {
                @if (groups().length > 1) { <tr class="ts-group"><td colspan="7">{{ moduleName(g.module) }}</td></tr> }
                @for (r of g.rows; track r.id) {
                  <tr [attr.data-step]="r.module + ':' + r.kind + ':' + r.key">
                    @if (r.row; as s) {
                      @let m = meter(s.averageDays, s.tatDays);
                      <td><button type="button" class="link" (click)="review.emit(r.id)">{{ r.name }}</button><span class="k">{{ r.note }}</span></td>
                      <td [attr.data-label]="'Finished' | t: 'staff.tatDashboard.steps.column.finished'" class="rt">{{ s.steps }}</td>
                      <td [attr.data-label]="'Late' | t: 'staff.tatDashboard.steps.column.late'" class="rt" [class.text-danger]="s.late > 0">{{ s.late }}</td>
                      <td [attr.data-label]="'Average' | t: 'staff.tatDashboard.steps.column.averageShort'" class="rt">{{ '{days} d' | t: 'staff.tatDashboard.steps.kpi.d' : { days: days(s.averageDays) } }}</td>
                      <td [attr.data-label]="'TAT' | t: 'staff.tatDashboard.steps.column.tatShort'" class="rt">{{ s.tatDays === null ? '–' : ('{days} d' | t: 'staff.tatDashboard.steps.kpi.d' : { days: days(s.tatDays) }) }}</td>
                      <td [attr.data-label]="'Average against TAT' | t: 'staff.tatDashboard.steps.column.bar'" class="vs"><span class="mbar" role="img" [attr.aria-label]="barText(s)"><span [class.over]="m.over" [style.width.%]="m.fill"></span>@if (m.mark !== null) { <em [style.left.%]="m.mark"></em> }</span></td>
                      <td [attr.data-label]="'Verdict' | t: 'staff.tatDashboard.steps.column.verdict'"><span class="pill" [class]="'pill ' + tone(s.verdict)">{{ verdictName(s.verdict) }}</span></td>
                    } @else {
                      <td class="muted">{{ r.name }}<span class="k">{{ r.note }}</span></td>
                      <td [attr.data-label]="'Finished' | t: 'staff.tatDashboard.steps.column.finished'" class="rt muted">0</td><td [attr.data-label]="'Late' | t: 'staff.tatDashboard.steps.column.late'" class="rt muted">–</td><td [attr.data-label]="'Average' | t: 'staff.tatDashboard.steps.column.averageShort'" class="rt muted">–</td>
                      <td [attr.data-label]="'TAT' | t: 'staff.tatDashboard.steps.column.tatShort'" class="rt">{{ r.tatDays === null ? '–' : ('{days} d' | t: 'staff.tatDashboard.steps.kpi.d' : { days: days(r.tatDays) }) }}</td>
                      <td class="none"></td>
                      <td [attr.data-label]="'Verdict' | t: 'staff.tatDashboard.steps.column.verdict'"><span class="pill">{{ 'Not judged' | t: 'staff.tatDashboard.steps.notJudged' }}</span></td>
                    }
                  </tr>
                }
              }
            </tbody>
          </table>
        </div>
      } @else {
        <p class="empty" style="margin: 16px 20px">{{ 'No finished steps under these filters' | t: 'staff.tatDashboard.steps.none' }}</p>
      }
      <p class="hint">{{ 'Counts the steps of open cases and of those closed in the last 13 months. A status counts only when its start and end dates are kept. On time: up to 20% late; mostly late: half or more.' | t: 'staff.tatDashboard.steps.hint2' }}</p>
    </section>
  `,
})
export class TatSteps {
  readonly steps = input.required<TatStepRow[]>();
  /** The journey (the stages in order and who holds them). */
  readonly journey = input<TatJourneyStage[]>([]);
  /** A stage to review ("module|kind|key"). */
  readonly review = output<string>();

  protected readonly kind = signal<'' | 'status' | 'relation'>('');
  protected readonly days = tatDays;
  protected readonly meter = tatMeter;
  protected readonly moduleName = tatModuleName;
  protected readonly verdictName = tatVerdictName;

  protected readonly kinds: { key: '' | 'status' | 'relation'; label: () => string }[] = [
    { key: '', label: () => t('staff.tatDashboard.steps.kind.all', 'All') },
    { key: 'status', label: () => t('staff.tatDashboard.steps.kind.stages', 'Stages') },
    { key: 'relation', label: () => t('staff.tatDashboard.steps.kind.relation', 'Relations') },
  ];

  /** Per module: its journey's statuses in order (finished or not), then its other finished statuses and its relations. */
  protected readonly groups = computed(() => {
    const steps = this.steps();
    const modules = [...new Set([...this.journey().map((s) => s.module), ...steps.map((s) => s.module)])];
    return modules.map((module) => {
      const rows: Row[] = [];
      const statuses = steps.filter((s) => s.module === module && s.kind === 'status');
      const stages = this.journey().filter((s) => s.module === module);
      if (this.kind() !== 'relation') {
        stages.forEach((s, i) => {
          // 2026-12-25: a status held by the unit, the Operation Admin and the agency in turn (main's first) is measured once: one row.
          const same = stages.map((x, n) => ({ x, n })).filter((x) => x.x.status === s.status);
          if (same[0].n !== i) return;
          const last = same.at(-1)!.n;
          const row = statuses.find((x) => x.key === s.status) ?? null;
          const who = same.map((x) => (x.x.unitHeld ? t('staff.tatDashboard.journey.unitChip', "Unit's time") : tatOwnerName(x.x.owner))).join(', ');
          const n = last > i ? t('staff.tatDashboard.steps.stepRange', '{from} to {to}', { from: i + 1, to: last + 1 }) : i + 1;
          rows.push({ id: tatStageId({ module, kind: 'status', key: s.status }), module, kind: 'status', key: s.status, name: s.name, row,
            note: row ? t('staff.tatDashboard.steps.stepOf', 'Step {n} · {owner}', { n, owner: who })
              : t('staff.tatDashboard.steps.noneYet', 'Step {n} · none finished yet', { n }), tatDays: s.counts[0]?.tatDays ?? null });
        });
        for (const s of statuses.filter((x) => !stages.some((j) => j.status === x.key)))
          rows.push({ id: tatStageId(s), module, kind: 'status', key: s.key, name: s.name, row: s, note: t('staff.tatDashboard.stageKind.status', 'Status'), tatDays: s.tatDays });
      }
      if (this.kind() !== 'status') {
        for (const s of steps.filter((x) => x.module === module && x.kind === 'relation'))
          rows.push({ id: tatStageId(s), module, kind: 'relation', key: s.key, name: s.name, row: s, note: t('staff.tatDashboard.stageKind.relation', 'Relation'), tatDays: s.tatDays });
      }
      return { module, rows };
    }).filter((g) => g.rows.length && g.rows.some((r) => r.row || this.kind() !== 'relation'));
  });

  /** The figures: steps finished in time and late, and the stage slowest against its TAT. */
  protected readonly totals = computed(() => {
    const rows = this.steps().filter((r) => !this.kind() || r.kind === this.kind());
    let steps = 0, within = 0, late = 0;
    let slowest: TatStepRow | null = null;
    for (const r of rows) {
      steps += r.steps;
      within += r.within;
      late += r.late;
      if (r.tatDays && r.steps && (!slowest || r.averageDays / r.tatDays > slowest.averageDays / slowest.tatDays!)) slowest = r;
    }
    const timed = within + late;
    return { steps, within, late, stages: rows.length, onTime: timed ? Math.round((100 * within) / timed) : null, slowest };
  });

  protected tone(v: TatVerdict): string {
    return v === 'on-time' ? 'p-good' : v === 'some-delays' ? 'p-warn' : v === 'mostly-late' ? 'p-bad' : '';
  }

  protected barText(r: TatStepRow): string {
    return r.tatDays === null
      ? t('staff.tatDashboard.stuck.barNoTat', '{days} days on average · no TAT', { days: tatDays(r.averageDays) })
      : t('staff.tatDashboard.stuck.bar', '{days} days on average · TAT {tat} days', { days: tatDays(r.averageDays), tat: tatDays(r.tatDays) });
  }
}
