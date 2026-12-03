import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { IndianTimePipe } from '../../staff/utc-time';
import { PageHead } from '../shared/page-head';
import { FEEDBACK_CATEGORIES, FeedbackCategory, MyFeedbackTicket, categoryName, ticketStatusName } from './feedback-api';

interface CreatedResponse {
  message: string;
  id: number;
  ticketNo: string;
}

/**
 * 2026-12-03 (the product owner approved the Feedback module): "My feedback": the unit's feedback, suggestions and complaints
 * with their ticket number, status and the replies of the ZED team, and the form for a new one (category, the Admin's
 * sub-category, subject, message and an optional PDF / JPG / PNG of up to 5 MB). The reply is also e-mailed to the unit.
 */
@Component({
  selector: 'zed-msme-my-feedback',
  imports: [FormsModule, PageHead, TextPipe, IndianTimePipe],
  template: `
    <div class="container">
      <zed-page-head [crumbs]="crumbs()" [title]="'My feedback' | t: 'msme.feedback.my.title'"
                     [subtitle]="'Share feedback, a suggestion or a complaint with the ZED team and follow the replies here.' | t: 'msme.feedback.my.sub'">
        @if (!showForm()) {
          <button type="button" class="btn btn-primary" (click)="openForm()">{{ 'New feedback or complaint' | t: 'msme.feedback.my.newButton' }}</button>
        }
      </zed-page-head>

      @if (created()) { <div class="alert alert-success" role="status">{{ created() }}</div> }

      @if (showForm()) {
        <section class="zed-card mb-4" aria-labelledby="fbFormTitle">
          <h2 class="fb-h" id="fbFormTitle">{{ 'New feedback, suggestion or complaint' | t: 'msme.feedback.form.title' }}</h2>
          @if (formError()) { <div class="alert alert-danger" role="alert">{{ formError() }}</div> }
          <form (ngSubmit)="send()" novalidate>
            <div class="form-grid">
              <span class="lbl">{{ 'Type' | t: 'msme.feedback.form.categoryLabel' }}</span>
              <div class="fb-seg" role="radiogroup" [attr.aria-label]="'Type' | t: 'msme.feedback.form.categoryLabel'">
                @for (c of categories; track c) {
                  <label class="fb-opt" [class.on]="category() === c">
                    <input type="radio" name="category" [value]="c" [checked]="category() === c" (change)="pickCategory(c)" /> {{ categoryLabel(c) }}
                  </label>
                }
              </div>
              @if (subOptions().length) {
                <label for="fbSub">{{ 'Sub-category' | t: 'msme.feedback.form.subCategoryLabel' }}</label>
                <select id="fbSub" name="sub" class="form-select" [(ngModel)]="subId">
                  <option [ngValue]="null">{{ 'Choose' | t: 'msme.feedback.form.choose' }}</option>
                  @for (o of subOptions(); track o.id) { <option [ngValue]="o.id">{{ o.name }}</option> }
                </select>
              }
              <label for="fbSubject">{{ 'Subject' | t: 'msme.feedback.form.subjectLabel' }}</label>
              <input id="fbSubject" name="subject" class="form-control" maxlength="200" [(ngModel)]="subject" />
              <label for="fbMessage" class="align-self-start">{{ 'Message' | t: 'msme.feedback.form.messageLabel' }}</label>
              <textarea id="fbMessage" name="message" class="form-control" rows="5" maxlength="4000" [(ngModel)]="message"></textarea>
              <label for="fbFile">{{ 'Attachment (optional)' | t: 'msme.feedback.form.fileLabel' }}</label>
              <div>
                <input id="fbFile" type="file" class="form-control" accept=".pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png" (change)="pickFile($event)" />
                <small class="text-muted">{{ 'PDF, JPG or PNG, less than 5 MB.' | t: 'msme.feedback.form.fileHint' }}</small>
              </div>
            </div>
            <div class="form-actions">
              <button type="button" class="btn btn-secondary" [disabled]="busy()" (click)="showForm.set(false)">{{ 'Cancel' | t: 'msme.feedback.form.cancelButton' }}</button>
              <button type="submit" class="btn btn-primary" [disabled]="busy()">{{ 'Send' | t: 'msme.feedback.form.sendButton' }}</button>
            </div>
          </form>
        </section>
      }

      <section class="zed-card" aria-labelledby="fbListTitle">
        <h2 class="fb-h" id="fbListTitle">{{ 'Your tickets' | t: 'msme.feedback.my.listTitle' }}</h2>
        @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
        @for (k of tickets(); track k.id) {
          <article class="tk">
            <div class="tk-head">
              <div class="tk-title">
                <span class="tk-no">{{ k.ticketNo }}</span>
                <span class="tk-cat">{{ categoryLabel(k.category) }}@if (k.subCategory) { · {{ k.subCategory }} }</span>
              </div>
              <span class="status-badge" [class.is-success]="k.status === 'Resolved'" [class.is-pending]="k.status !== 'Resolved'">{{ statusLabel(k.status) }}</span>
            </div>
            <h3 class="tk-subject">{{ k.subject }}</h3>
            <p class="tk-msg">{{ k.message }}</p>
            <div class="tk-meta">
              {{ 'Sent on {date}' | t: 'msme.feedback.my.sentOn' : { date: (k.openedOn | indianTime) } }}
              @if (k.channel === 'App') { · {{ 'from the ZED MSME app' | t: 'msme.feedback.my.fromApp' }} }
              @if (k.attachmentName) { · <a [href]="'/api/msme/feedback/tickets/' + k.id + '/attachment'" target="_blank" rel="noopener">{{ 'Attachment' | t: 'msme.feedback.my.attachmentLink' }}</a> }
            </div>
            @for (r of k.replies; track $index) {
              <div class="tk-reply">
                <div class="tk-reply-head">{{ 'Reply from the ZED team, {date}' | t: 'msme.feedback.my.replyHead' : { date: (r.repliedOn | indianTime) } }}</div>
                <p class="mb-0">{{ r.reply }}</p>
              </div>
            }
          </article>
        } @empty {
          @if (!loading()) { <div class="no-data">{{ 'You have not sent any feedback yet.' | t: 'msme.feedback.my.empty' }}</div> }
        }
      </section>
    </div>
  `,
  styles: `
    .fb-h { font-size: 17px; font-weight: 700; color: #17373b; margin: 0 0 14px; }
    .form-grid { display: grid; grid-template-columns: 170px minmax(0, 1fr); gap: 14px 18px; align-items: center; }
    .form-grid > label, .form-grid > .lbl { margin: 0; font-weight: 600; }
    .form-grid > .align-self-start { padding-top: 9px; }
    .form-grid textarea { min-height: 120px; resize: vertical; }
    .fb-seg { display: flex; flex-wrap: wrap; gap: 8px; }
    .fb-opt { display: inline-flex; align-items: center; gap: 6px; padding: 6px 14px; border: 1px solid #c9d7d9; border-radius: 18px; cursor: pointer; }
    .fb-opt.on { background: #e5f3f3; border-color: #2f7c83; font-weight: 600; }
    .form-actions { display: flex; justify-content: flex-end; gap: 8px; margin-top: 18px; }
    .tk { border: 1px solid #dde7e8; border-radius: 10px; padding: 14px 16px; margin-bottom: 12px; }
    .tk-head { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 8px; }
    .tk-title { display: flex; flex-wrap: wrap; gap: 4px 12px; align-items: baseline; }
    .tk-no { font-weight: 800; color: #1f5c61; }
    .tk-cat { font-size: 13px; color: #5f6f70; }
    .tk-subject { font-size: 15px; font-weight: 700; margin: 8px 0 4px; overflow-wrap: anywhere; }
    .tk-msg { white-space: pre-line; margin: 0 0 6px; overflow-wrap: anywhere; }
    .tk-meta { font-size: 12px; color: #5f6f70; }
    .tk-reply { margin-top: 10px; padding: 10px 12px; background: #f1f8f8; border-left: 3px solid #2f7c83; border-radius: 6px; white-space: pre-line; overflow-wrap: anywhere; }
    .tk-reply-head { font-size: 12px; font-weight: 700; color: #1f5c61; margin-bottom: 4px; }
    @media (max-width: 767.98px) { .form-grid { grid-template-columns: minmax(0, 1fr); gap: 6px; } .form-actions .btn { flex: 1; } }
  `,
})
export class MyFeedbackPage implements OnInit {
  private readonly http = inject(HttpClient);

  protected readonly categories = FEEDBACK_CATEGORIES;
  protected readonly tickets = signal<MyFeedbackTicket[]>([]);
  protected readonly options = signal<FeedbackCategory[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly showForm = signal(false);
  protected readonly busy = signal(false);
  protected readonly formError = signal('');
  protected readonly created = signal('');
  protected readonly category = signal<string>('Feedback');
  protected subId: number | null = null;
  protected subject = '';
  protected message = '';
  private file: File | null = null;

  protected readonly subOptions = computed(() => this.options().filter((o) => o.category === this.category()));
  protected readonly crumbs = computed(() => [{ label: t('msme.feedback.crumb.home', 'Home'), link: '/msme/dashboard' }, { label: t('msme.feedback.crumb.my', 'My feedback') }]);
  protected readonly categoryLabel = categoryName;
  protected readonly statusLabel = ticketStatusName;

  ngOnInit(): void {
    void this.load();
    this.http.get<FeedbackCategory[]>('/api/msme/feedback/categories').subscribe({ next: (r) => this.options.set(r ?? []), error: () => this.options.set([]) });
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    try {
      this.tickets.set(await firstValueFrom(this.http.get<MyFeedbackTicket[]>('/api/msme/feedback/tickets')));
      this.error.set('');
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    } finally {
      this.loading.set(false);
    }
  }

  protected openForm(): void {
    this.created.set('');
    this.formError.set('');
    this.showForm.set(true);
  }

  protected pickCategory(c: string): void {
    this.category.set(c);
    this.subId = null;
  }

  protected pickFile(event: Event): void {
    this.file = (event.target as HTMLInputElement).files?.[0] ?? null;
  }

  protected async send(): Promise<void> {
    this.formError.set('');
    if (this.subOptions().length && this.subId === null) return this.formError.set(t('msme.feedback.form.subCategoryError', 'Please choose a sub-category.'));
    if (!this.subject.trim()) return this.formError.set(t('msme.feedback.form.subjectError', 'Please enter a subject.'));
    if (!this.message.trim()) return this.formError.set(t('msme.feedback.form.messageError', 'Please enter your message.'));
    if (this.file && (this.file.size > 5 * 1024 * 1024 || !/\.(pdf|jpe?g|png)$/i.test(this.file.name)))
      return this.formError.set(t('msme.feedback.form.fileError', 'Please attach a PDF, JPG or PNG file of less than 5 MB.'));
    const form = new FormData();
    form.append('category', this.category());
    if (this.subId !== null) form.append('categoryId', String(this.subId));
    form.append('subject', this.subject.trim());
    form.append('message', this.message.trim());
    if (this.file) form.append('file', this.file, this.file.name);
    this.busy.set(true);
    try {
      const r = await firstValueFrom(this.http.post<CreatedResponse>('/api/msme/feedback/tickets', form));
      this.created.set(t('msme.feedback.form.created', 'Thank you. Your ticket number is {no}. We have sent you an e-mail.', { no: r.ticketNo }));
      this.showForm.set(false);
      this.subject = '';
      this.message = '';
      this.subId = null;
      this.file = null;
      await this.load();
    } catch (e) {
      this.formError.set(apiErrorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}
