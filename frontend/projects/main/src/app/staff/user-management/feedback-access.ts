import { HttpClient } from '@angular/common/http';
import { Component, inject, output, signal } from '@angular/core';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { feedbackModuleLabel } from '../feedback/module-tabs';
import { SideDrawer } from '../side-drawer';

/** A people type of the chosen portal with its two switches. */
export interface TypeAccess {
  type: string;
  module: string;
  organisation: boolean;
  feedback: boolean;
  ratings: boolean;
}

interface AccessResponse {
  portal: string;
  types: TypeAccess[];
}

export const FEEDBACK_ACCESS_API = '/api/staff/accounts/feedback-access';

/**
 * 2026-12-11 (the user: "in all users give the option for selection of feedback and rating based on modules", approved mock-up: one
 * switch per user type): Admin → User Management → "Feedback and ratings" (side panel): for the chosen portal's agencies and their
 * people, whether each type sees its own feedback and its ratings. An agency or organisation sees itself and its team, an assessor or
 * consultant only itself, never the unit's name. The Master Admins and the Dashboard Admin keep their own ticks on their forms.
 */
@Component({
  selector: 'zed-feedback-access',
  imports: [SideDrawer, TextPipe],
  template: `
    <zed-side-drawer id="feedback-access" [title]="'Feedback and ratings' | t: 'staff.userManagement.feedbackAccess.title'"
                     [subtitle]="'Who sees their own feedback and ratings, by user type' | t: 'staff.userManagement.feedbackAccess.sub'" (closed)="closed.emit()">
      @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
      @if (saved()) { <div class="alert alert-success" role="status">{{ 'Saved. People see the change in their menu when they sign in next.' | t: 'staff.userManagement.feedbackAccess.saved' }}</div> }
      <p class="fx-note">{{ 'Master Admins and the Dashboard Admin are given these on their own login form.' | t: 'staff.userManagement.feedbackAccess.note' }}</p>
      <table class="table table-zed fx-table">
        <thead>
          <tr>
            <th>{{ 'User type' | t: 'staff.userManagement.feedbackAccess.colType' }}</th>
            <th class="text-center">{{ 'Feedback' | t: 'staff.userManagement.feedbackAccess.colFeedback' }}</th>
            <th class="text-center">{{ 'Ratings' | t: 'staff.userManagement.feedbackAccess.colRatings' }}</th>
          </tr>
        </thead>
        <tbody>
          @for (a of types(); track a.type) {
            <tr>
              <td><b>{{ typeLabel(a.type) }}</b><br /><small>{{ moduleLabel(a.module) }} · {{ a.organisation ? ('Itself and its team' | t: 'staff.userManagement.feedbackAccess.team') : ('Only itself' | t: 'staff.userManagement.feedbackAccess.self') }}</small></td>
              <td class="text-center"><input type="checkbox" class="form-check-input" [attr.aria-label]="('Feedback' | t: 'staff.userManagement.feedbackAccess.colFeedback') + ': ' + typeLabel(a.type)" [checked]="a.feedback" (change)="toggle(a, 'feedback')" /></td>
              <td class="text-center"><input type="checkbox" class="form-check-input" [attr.aria-label]="('Ratings' | t: 'staff.userManagement.feedbackAccess.colRatings') + ': ' + typeLabel(a.type)" [checked]="a.ratings" (change)="toggle(a, 'ratings')" /></td>
            </tr>
          } @empty {
            <tr><td colspan="3" class="no-data">{{ 'Loading…' | t: 'staff.userManagement.feedbackAccess.loading' }}</td></tr>
          }
        </tbody>
      </table>
      <p class="fx-note">{{ 'The units\\' names, ZED IDs and states are never shown to them.' | t: 'staff.userManagement.feedbackAccess.anonymous' }}</p>
      <div drawer-foot class="fx-foot">
        <button type="button" class="btn btn-secondary" (click)="closed.emit()">{{ 'Close' | t: 'staff.userManagement.feedbackAccess.close' }}</button>
        <button type="button" class="btn btn-primary" [disabled]="busy() || !types().length" (click)="save()">{{ 'Save' | t: 'staff.userManagement.feedbackAccess.save' }}</button>
      </div>
    </zed-side-drawer>
  `,
  styles: `
    .fx-note { font-size: 13px; color: #3d5559; }
    .fx-table td small { font-size: 12px; color: #5f6f70; }
    .fx-foot { display: flex; justify-content: flex-end; gap: 8px; }
  `,
})
export class FeedbackAccessPanel {
  private readonly http = inject(HttpClient);

  readonly closed = output<void>();

  protected readonly types = signal<TypeAccess[]>([]);
  protected readonly portal = signal('main');
  protected readonly error = signal('');
  protected readonly saved = signal(false);
  protected readonly busy = signal(false);

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.get<AccessResponse>(FEEDBACK_ACCESS_API));
      this.portal.set(r.portal);
      this.types.set(r.types);
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    }
  }

  protected toggle(a: TypeAccess, key: 'feedback' | 'ratings'): void {
    this.saved.set(false);
    this.types.update((list) => list.map((x) => (x.type === a.type ? { ...x, [key]: !x[key] } : x)));
  }

  protected async save(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      const r = await firstValueFrom(this.http.put<AccessResponse>(FEEDBACK_ACCESS_API, {
        types: this.types().map((x) => ({ type: x.type, feedback: x.feedback, ratings: x.ratings })),
      }));
      this.types.set(r.types);
      this.saved.set(true);
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }

  protected moduleLabel(module: string): string {
    return feedbackModuleLabel(module);
  }

  /** The type's name on the chosen portal (the Surveillance portal's agencies and assessors are its surveillance ones). */
  protected typeLabel(type: string): string {
    const surveillance = this.portal() === 'surveillance';
    switch (type) {
      case 'AssessmentAgency': return surveillance ? t('staff.userManagement.feedbackAccess.type.surveillanceAgency', 'Surveillance agencies')
        : t('staff.userManagement.feedbackAccess.type.assessmentAgency', 'Assessment agencies');
      case 'Assessor': return surveillance ? t('staff.userManagement.feedbackAccess.type.surveillanceAssessor', 'Surveillance assessors')
        : t('staff.userManagement.feedbackAccess.type.assessor', 'Assessors');
      case 'ConsultantOrganisation': return t('staff.userManagement.feedbackAccess.type.consultantOrganisation', 'Consultant organisations');
      case 'Consultant': return t('staff.userManagement.feedbackAccess.type.consultant', 'Consultants');
      case 'IncentiveAgency': return t('staff.userManagement.feedbackAccess.type.incentiveAgency', 'Incentive agencies');
      case 'VerificationOfficer': return t('staff.userManagement.feedbackAccess.type.verificationOfficer', 'Verification officers');
      default: return type;
    }
  }
}
