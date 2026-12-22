import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { SideDrawer } from '../../staff/side-drawer';
import { PageHead } from '../shared/page-head';
import {
  FEEDBACK_MODULES, FeedbackAnswer, GivenFeedback, MyFeedback, PendingFeedback, channelName, moduleName, moduleOf, stageForm, stageTitle,
} from './feedback-api';
import { FeedbackCard } from './feedback-card';
import { FeedbackGiven } from './feedback-given';

/**
 * 2026-12-14 (the user: "Feedback tab is missing"): the menu's Feedback page, as the ZED MSME app's "Your feedback" screen.
 * 2026-12-22 (the user: "Applicant submitted that feedback but he is not able to see the feedback what he has given ... note at what
 * stage he has given the feedback. Enhance the UI also"; approved design): the counts, a module filter, "Waiting for your feedback"
 * (the forms still to answer, those put off with "Not now" too, each opening the form in a side panel) and "Feedback you gave"
 * (stage, module, dates, rating, where; View opens the answers read only). The dashboard's band keeps only the forms not put off.
 */
@Component({
  selector: 'zed-feedback-page',
  imports: [PageHead, FeedbackCard, FeedbackGiven, SideDrawer, DatePipe, TextPipe],
  template: `
    <div class="container pt-3 pb-4">
      <zed-page-head [crumbs]="crumbs()" [title]="'Your feedback' | t: 'msme.feedback.page.title'" />
      <div class="fp-top">
        <p class="fp-lead">{{ 'Tell us how each step went. You can see every feedback you gave below.' | t: 'msme.feedback.page.lead' }}</p>
        <div class="fp-tiles">
          <div class="fp-tile todo"><b data-count-waiting>{{ waiting().length }}</b><span>{{ 'Waiting for you' | t: 'msme.feedback.page.tileWaiting' }}</span></div>
          <div class="fp-tile done"><b data-count-given>{{ given().length }}</b><span>{{ 'Given' | t: 'msme.feedback.page.tileGiven' }}</span></div>
        </div>
      </div>
      <div class="fp-filter" role="group" [attr.aria-label]="'Module' | t: 'msme.feedback.page.filterAria'">
        <button type="button" class="fp-chip" [class.on]="!module()" [attr.aria-pressed]="!module()" (click)="module.set('')">{{ 'All' | t: 'msme.feedback.page.filterAll' }}</button>
        @for (m of modules; track m) {
          <button type="button" class="fp-chip" [class.on]="module() === m" [attr.aria-pressed]="module() === m" (click)="module.set(m)">{{ moduleName(m) }}</button>
        }
      </div>
      @if (thanks()) { <div class="alert alert-success" role="status">{{ thanks() }}</div> }
      @if (loadError()) { <div class="alert alert-warning" role="alert">{{ loadError() }}</div> }

      <section class="fp-panel" aria-labelledby="fpWaiting">
        <div class="fp-ph">
          <h2 id="fpWaiting">{{ 'Waiting for your feedback' | t: 'msme.feedback.page.waitingTitle' }} <span class="fp-n todo">{{ shownWaiting().length }}</span></h2>
          <p>{{ 'It takes a minute. Optional questions can be left blank.' | t: 'msme.feedback.page.waitingSub' }}</p>
        </div>
        @for (f of shownWaiting(); track f.id) {
          <div class="fp-row" [attr.data-waiting]="f.id">
            <span class="fp-ico" [attr.data-module]="moduleOf(f)" aria-hidden="true">{{ short(moduleOf(f)) }}</span>
            <div class="fp-main">
              <div class="fp-stage">{{ title(f) }}</div>
              <div class="fp-meta">
                <span class="fb-mod" [attr.data-module]="moduleOf(f)">{{ moduleName(moduleOf(f)) }}</span>
                @if (form(f)) { <span>{{ form(f) }}</span> }
                <span>{{ 'Asked on {date}' | t: 'msme.feedback.card.askedOn' : { date: (f.createdOn | date: 'dd MMM yyyy' : '+0530') ?? '' } }}</span>
                <span>{{ '{n} questions' | t: 'msme.feedback.page.questions' : { n: f.fields?.length ?? 1 } }}</span>
                @if (f.status === 'Skipped') { <span class="fp-skip" data-skipped>{{ 'You chose "Not now"' | t: 'msme.feedback.page.skipped' }}</span> }
              </div>
            </div>
            <button type="button" class="btn btn-primary" (click)="open(f)">{{ 'Give feedback' | t: 'msme.feedback.page.giveButton' }}</button>
          </div>
        } @empty {
          @if (loaded()) { <p class="fp-none" data-none>{{ 'Nothing to answer just now. Thank you.' | t: 'msme.feedback.page.none' }}</p> }
        }
      </section>

      <section class="fp-panel" aria-labelledby="fpGiven">
        <div class="fp-ph">
          <h2 id="fpGiven">{{ 'Feedback you gave' | t: 'msme.feedback.page.givenTitle' }} <span class="fp-n done">{{ shownGiven().length }}</span></h2>
          <p>{{ 'Read only. Open one to see your answers.' | t: 'msme.feedback.page.givenSub' }}</p>
        </div>
        @if (shownGiven().length) {
          <table class="table fp-table mb-0">
            <thead><tr>
              <th>{{ 'Stage' | t: 'msme.feedback.page.colStage' }}</th><th>{{ 'Module' | t: 'msme.feedback.page.colModule' }}</th>
              <th>{{ 'Asked on' | t: 'msme.feedback.given.askedOn' }}</th><th>{{ 'Given on' | t: 'msme.feedback.given.givenOn' }}</th>
              <th>{{ 'Your rating' | t: 'msme.feedback.page.colRating' }}</th><th>{{ 'Given in' | t: 'msme.feedback.given.channel' }}</th>
              <th><span class="visually-hidden">{{ 'View' | t: 'msme.feedback.page.viewButton' }}</span></th>
            </tr></thead>
            <tbody>
              @for (g of shownGiven(); track g.id) {
                <tr [attr.data-given]="g.id">
                  <td><div class="fp-st">{{ title(g) }}</div>@if (form(g)) { <div class="fp-sub">{{ form(g) }}</div> }</td>
                  <td><span class="fb-mod" [attr.data-module]="g.module">{{ moduleName(g.module) }}</span></td>
                  <td>{{ g.askedOn | date: 'dd MMM yyyy' : '+0530' }}</td>
                  <td>{{ g.givenOn | date: 'dd MMM yyyy, h:mm a' : '+0530' }}</td>
                  <td>
                    @if (g.stars) {
                      <span class="fb-stars" [attr.aria-label]="'{n} of 5 stars' | t: 'msme.feedback.card.starAria' : { n: g.stars }">@for (s of [1, 2, 3, 4, 5]; track s) {<span [class.off]="s > g.stars">★</span>}</span>
                    } @else { <span class="fp-sub">{{ 'No rating question' | t: 'msme.feedback.page.noRating' }}</span> }
                  </td>
                  <td><span class="fp-via">{{ channelName(g.channel) }}</span></td>
                  <td><button type="button" class="btn btn-primary btn-sm" (click)="viewing.set(g)">{{ 'View' | t: 'msme.feedback.page.viewButton' }}</button></td>
                </tr>
              }
            </tbody>
          </table>
        } @else if (loaded()) {
          <p class="fp-none" data-none-given>{{ 'You have not given any feedback yet.' | t: 'msme.feedback.page.noneGiven' }}</p>
        }
      </section>
    </div>

    @if (answering(); as f) {
      <zed-side-drawer id="fb-answer" [medium]="true" [title]="title(f)" [subtitle]="answerSub(f)" (closed)="answering.set(null)">
        <zed-feedback-card [item]="f" [panel]="true" [busy]="busy()" [error]="error()" (sent)="answer(f, $event)" (skipped)="skip(f)" [canSkip]="f.status !== 'Skipped'" />
      </zed-side-drawer>
    }
    @if (viewing(); as g) {
      <zed-side-drawer id="fb-given" [medium]="true" [title]="title(g)" [subtitle]="givenSub(g)" (closed)="viewing.set(null)">
        <zed-feedback-given [item]="g" />
        <div drawer-foot class="fp-foot">
          <span>{{ "Feedback can't be changed once it is given." | t: 'msme.feedback.given.readOnly' }}</span>
          <button type="button" class="btn btn-primary" (click)="viewing.set(null)">{{ 'Close' | t: 'msme.feedback.given.close' }}</button>
        </div>
      </zed-side-drawer>
    }
  `,
  styles: `
    .fp-top { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: flex-end; gap: 12px 16px; margin: -6px 0 14px; }
    .fp-lead { margin: 0; font-size: 13.5px; color: #5f6f70; }
    .fp-tiles { display: flex; gap: 12px; }
    .fp-tile { min-width: 140px; padding: 8px 16px; border-radius: 12px; border: 1px solid; }
    .fp-tile b { display: block; font-size: 22px; }
    .fp-tile span { font-size: 12px; font-weight: 600; color: #5f6f70; }
    .fp-tile.todo { background: #fff7e8; border-color: #f1d9a6; color: #8a5a00; }
    .fp-tile.done { background: #eef8f1; border-color: #c4e5cf; color: #1d6b35; }
    .fp-filter { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 14px; }
    .fp-chip { padding: 6px 14px; border: 1px solid #c9d7d9; border-radius: 16px; background: #fff; font-size: 13px; font-weight: 600; color: #33474a; }
    .fp-chip.on { background: var(--zt-dark); border-color: var(--zt-dark); color: #fff; }
    .fp-panel { margin-bottom: 18px; background: #fff; border: 1px solid #dde7e8; border-radius: 14px; overflow: hidden; }
    .fp-ph { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 4px 12px; padding: 14px 20px; border-bottom: 1px solid #e6eded; }
    .fp-ph h2 { margin: 0; font-size: 17px; font-weight: 700; color: var(--zt-ink); }
    .fp-ph p { margin: 0; font-size: 12.5px; color: #5f6f70; }
    .fp-n { margin-left: 6px; padding: 2px 9px; border-radius: 10px; font-size: 12px; font-weight: 800; }
    .fp-n.todo { background: #fdecc8; color: #7a4b00; }
    .fp-n.done { background: #d7efe0; color: #1d6b35; }
    .fp-row { display: grid; grid-template-columns: 44px minmax(0, 1fr) auto; gap: 14px; align-items: center; margin: 0 20px; padding: 14px 0; border-bottom: 1px solid #eef2f2; }
    .fp-row:last-of-type { border-bottom: 0; }
    .fp-ico { width: 44px; height: 44px; border-radius: 12px; display: grid; place-items: center; font-size: 11.5px; font-weight: 800; background: var(--zt-tint); color: var(--zt-dark); }
    .fp-ico[data-module='Handholding'] { background: #ece6f6; color: #5a3f8c; }
    .fp-ico[data-module='Surveillance'] { background: #e4edf9; color: #2b5a92; }
    .fp-ico[data-module='Incentives'] { background: #fbeedd; color: #8a5a00; }
    .fp-stage, .fp-st { font-size: 15px; font-weight: 700; color: var(--zt-ink); overflow-wrap: anywhere; }
    .fp-st { font-size: 13.5px; }
    .fp-meta { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 12px; margin-top: 4px; font-size: 12.5px; color: #5f6f70; }
    .fp-skip, .fp-via { padding: 2px 9px; border-radius: 10px; background: #eceff1; color: #4a5560; font-size: 11.5px; font-weight: 700; }
    .fp-sub { font-size: 12px; color: #5f6f70; overflow-wrap: anywhere; }
    .fp-none { margin: 0; padding: 18px 20px; text-align: center; font-size: 14px; font-weight: 600; color: #5f6f70; }
    .fp-table td { vertical-align: middle; font-size: 13px; }
    .fp-foot { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 10px; width: 100%; font-size: 12.5px; color: #5f6f70; }
    @media (max-width: 767.98px) {
      .fp-row { grid-template-columns: minmax(0, 1fr); margin: 0 16px; }
      .fp-ico { display: none; }
      .fp-table thead { display: none; }
      .fp-table tr, .fp-table td { display: block; border: 0; }
      .fp-table tr { padding: 10px 16px; border-bottom: 1px solid #eef2f2; }
      .fp-table td { padding: 3px 0; }
    }
  `,
})
export class FeedbackPage implements OnInit {
  private readonly http = inject(HttpClient);

  protected readonly crumbs = computed(() => [
    { label: t('msme.feedback.page.crumbHome', 'Home'), link: '/msme/dashboard' },
    { label: t('msme.feedback.page.crumb', 'Your feedback') },
  ]);
  protected readonly modules = FEEDBACK_MODULES;
  protected readonly moduleName = moduleName;
  protected readonly channelName = channelName;
  protected readonly moduleOf = moduleOf;

  protected readonly waiting = signal<PendingFeedback[]>([]);
  protected readonly given = signal<GivenFeedback[]>([]);
  protected readonly loaded = signal(false);
  protected readonly loadError = signal('');
  protected readonly module = signal('');
  protected readonly answering = signal<PendingFeedback | null>(null);
  protected readonly viewing = signal<GivenFeedback | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly thanks = signal('');

  protected readonly shownWaiting = computed(() => this.waiting().filter((f) => !this.module() || moduleOf(f) === this.module()));
  protected readonly shownGiven = computed(() => this.given().filter((g) => !this.module() || g.module === this.module()));

  ngOnInit(): void {
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.get<MyFeedback>('/api/msme/feedback/mine'));
      this.waiting.set(r?.waiting ?? []);
      this.given.set(r?.given ?? []);
      this.loadError.set('');
    } catch (e) {
      this.loadError.set(apiErrorMessage(e));
    } finally {
      this.loaded.set(true);
    }
  }

  protected title(f: PendingFeedback | GivenFeedback): string {
    return stageTitle(f);
  }

  protected form(f: PendingFeedback | GivenFeedback): string {
    return stageForm(f);
  }

  /** The module's short mark in the row's square. */
  protected short(module: string | null | undefined): string {
    switch (module) {
      case 'Handholding': return t('msme.feedback.page.shortHandholding', 'HH');
      case 'Surveillance': return t('msme.feedback.page.shortSurveillance', 'SURV');
      case 'Incentives': return t('msme.feedback.page.shortIncentives', 'INC');
      default: return t('msme.feedback.page.shortCertification', 'CERT');
    }
  }

  protected answerSub(f: PendingFeedback): string {
    return [moduleName(moduleOf(f)), stageForm(f)].filter(Boolean).join(' · ');
  }

  protected givenSub(g: GivenFeedback): string {
    return [moduleName(g.module), stageForm(g)].filter(Boolean).join(' · ');
  }

  protected open(f: PendingFeedback): void {
    this.error.set('');
    this.thanks.set('');
    this.answering.set(f);
  }

  protected async answer(f: PendingFeedback, a: FeedbackAnswer): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.http.post<MessageResponse>(`/api/msme/feedback/pending/${f.id}`, a));
      this.answering.set(null);
      this.waiting.update((list) => list.filter((x) => x.id !== f.id));
      this.thanks.set(t('msme.feedback.page.thanks', 'Thank you. You can see this feedback under "Feedback you gave".'));
      await this.load();
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }

  /** "Not now": the form stays on this page (marked), and leaves the dashboard. */
  protected async skip(f: PendingFeedback): Promise<void> {
    this.busy.set(true);
    try {
      await firstValueFrom(this.http.post<MessageResponse>(`/api/msme/feedback/pending/${f.id}/skip`, {}));
      this.waiting.update((list) => list.map((x) => (x.id === f.id ? { ...x, status: 'Skipped' } : x)));
      this.answering.set(null);
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}
