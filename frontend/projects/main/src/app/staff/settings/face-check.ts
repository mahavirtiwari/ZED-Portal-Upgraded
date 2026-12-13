import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';

interface FaceCheckSettings {
  threshold: number;
  attempts: number;
  defaultThreshold: number;
  defaultAttempts: number;
  minThreshold: number;
  maxThreshold: number;
  minAttempts: number;
  maxAttempts: number;
}

/**
 * 2026-12-04 (the user): Admin → Face Check. The punch-in / punch-out selfie of the ZED SA and ZED Consultant apps is matched
 * on the server with the assessor's or consultant's registered photo. The match threshold and the selfies a punch may take
 * (after the last one the punch is accepted and flagged for the Admin's review). Main portal (the three app APIs read it).
 */
@Component({
  selector: 'zed-staff-face-check-settings',
  imports: [FormsModule, TextPipe],
  template: `
    <div class="page-head">
      <div>
        <h3 class="registration-title">{{ 'Face Check' | t: 'staff.faceCheck.title' }}</h3>
        <p class="page-sub">{{ 'The punch-in and punch-out selfie of the ZED SA and ZED Consultant apps, matched with the registered photo.' | t: 'staff.faceCheck.sub' }}</p>
      </div>
    </div>
    @if (error()) {
      <div class="alert alert-danger" role="alert">{{ error() }}</div>
    }
    @if (success()) {
      <div class="alert alert-success" role="status">{{ success() }}</div>
    }
    @if (s(); as v) {
      <form class="zed-card" (ngSubmit)="save()" novalidate>
        <h5 class="card-title">{{ 'Matching' | t: 'staff.faceCheck.card.title' }}</h5>
        <div class="row g-3">
          <div class="col-md-6">
            <label class="form-label" for="fc-threshold">{{ 'Match threshold' | t: 'staff.faceCheck.threshold.label' }}</label>
            <input id="fc-threshold" name="threshold" type="number" class="form-control" step="0.01" [min]="v.minThreshold" [max]="v.maxThreshold"
                   [ngModel]="threshold()" (ngModelChange)="threshold.set($event)" />
            <small class="form-text">{{ 'From {min} to {max}; default {def}. A higher value asks for a closer match.' | t: 'staff.faceCheck.threshold.help' : { min: v.minThreshold, max: v.maxThreshold, def: v.defaultThreshold } }}</small>
          </div>
          <div class="col-md-6">
            <label class="form-label" for="fc-attempts">{{ 'Selfies allowed per punch' | t: 'staff.faceCheck.attempts.label' }}</label>
            <input id="fc-attempts" name="attempts" type="number" class="form-control" step="1" [min]="v.minAttempts" [max]="v.maxAttempts"
                   [ngModel]="attempts()" (ngModelChange)="attempts.set($event)" />
            <small class="form-text">{{ 'From {min} to {max}; default {def}.' | t: 'staff.faceCheck.attempts.help' : { min: v.minAttempts, max: v.maxAttempts, def: v.defaultAttempts } }}</small>
          </div>
        </div>
        <ul class="fc-notes">
          <li>{{ 'When the selfie does not match, has no clear face or shows more than one face, the app asks for another selfie.' | t: 'staff.faceCheck.note.retake' }}</li>
          <li>{{ 'After the last selfie the punch is accepted and flagged for review in the attendance of the case.' | t: 'staff.faceCheck.note.flag' }}</li>
          <li>{{ 'A punch sent later from the offline queue is checked when it arrives and flagged the same way.' | t: 'staff.faceCheck.note.offline' }}</li>
          <li>{{ 'Without a registered photo (assessor or consultant form, else the training portal photo) the punch is marked "No reference photo".' | t: 'staff.faceCheck.note.reference' }}</li>
        </ul>
        <div class="form-actions">
          <button type="button" class="btn btn-secondary" [disabled]="busy()" (click)="defaults()">{{ 'Use defaults' | t: 'staff.faceCheck.defaultsButton' }}</button>
          <button type="submit" class="btn btn-primary" [disabled]="busy() || !dirty()">{{ 'Save' | t: 'staff.faceCheck.saveButton' }}</button>
        </div>
      </form>
    }
    @if (busy()) {
      <div class="loadingdiv"><div class="loader"></div></div>
    }
  `,
  styles: `
    .fc-notes { margin: 16px 0 0; padding-left: 18px; color: #4b5f61; font-size: 13px; }
    .fc-notes li { margin-bottom: 4px; }
    .form-text { font-size: 12px; color: #5f6f70; }
    .form-actions { display: flex; justify-content: flex-end; gap: 10px; margin-top: 16px; }
    .loadingdiv { position: fixed; inset: 0; background: rgba(0,0,0,.35); display: flex; align-items: center; justify-content: center; z-index: 2000; }
  `,
})
export class FaceCheckSettingsPage {
  private readonly http = inject(HttpClient);
  static readonly url = '/api/staff/settings/face-check';

  protected readonly s = signal<FaceCheckSettings | null>(null);
  protected readonly threshold = signal<number>(0.363);
  protected readonly attempts = signal<number>(3);
  protected readonly dirty = computed(() => {
    const v = this.s();
    return !!v && (Number(this.threshold()) !== v.threshold || Number(this.attempts()) !== v.attempts);
  });
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');

  constructor() {
    void this.load();
  }

  protected defaults(): void {
    const v = this.s();
    if (!v) return;
    this.threshold.set(v.defaultThreshold);
    this.attempts.set(v.defaultAttempts);
  }

  protected async save(): Promise<void> {
    const v = this.s();
    if (!v) return;
    this.error.set('');
    this.success.set('');
    const threshold = Number(this.threshold());
    const attempts = Number(this.attempts());
    // 2026-12-13 (Admin audit follow-up): the server's checks first, with its messages (a blank or 2.5 selfies was a binding error).
    if (`${this.threshold() ?? ''}` === '' || !(threshold >= v.minThreshold && threshold <= v.maxThreshold)) {
      this.error.set(t('staff.faceCheck.threshold.error', 'Please enter a match threshold from {min} to {max}.', { min: v.minThreshold.toFixed(2), max: v.maxThreshold.toFixed(2) }));
      return;
    }
    if (`${this.attempts() ?? ''}` === '' || !Number.isInteger(attempts) || attempts < v.minAttempts || attempts > v.maxAttempts) {
      this.error.set(t('staff.faceCheck.attempts.error', 'Please enter the selfies allowed per punch, from {min} to {max}.', { min: v.minAttempts, max: v.maxAttempts }));
      return;
    }
    this.busy.set(true);
    try {
      const r = await firstValueFrom(this.http.put<{ message: string; threshold?: number; attempts?: number }>(FaceCheckSettingsPage.url, { threshold, attempts }));
      // What the server stored (the threshold rounded to 3 decimals), not what was typed.
      const saved = { ...v, threshold: r.threshold ?? threshold, attempts: r.attempts ?? attempts };
      this.s.set(saved);
      this.threshold.set(saved.threshold);
      this.attempts.set(saved.attempts);
      this.success.set(r.message);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  private async load(): Promise<void> {
    this.busy.set(true);
    try {
      const v = await firstValueFrom(this.http.get<FaceCheckSettings>(FaceCheckSettingsPage.url));
      this.threshold.set(v.threshold);
      this.attempts.set(v.attempts);
      this.s.set(v);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
