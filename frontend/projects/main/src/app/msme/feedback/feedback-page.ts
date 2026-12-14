import { Component, computed } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { DashFeedback } from '../dashboard/dash-feedback';
import { PageHead } from '../shared/page-head';

/**
 * 2026-12-14 (the user: "Feedback tab is missing"): the menu's Feedback page, as the ZED MSME app's "Your feedback" screen:
 * the feedback cards waiting for an answer (the dashboard's band), with a line when there is none.
 */
@Component({
  selector: 'zed-feedback-page',
  imports: [PageHead, DashFeedback, TextPipe],
  template: `
    <div class="container pt-3 pb-4">
      <zed-page-head [crumbs]="crumbs()" [title]="'Your feedback' | t: 'msme.feedback.page.title'" />
      <zed-dash-feedback [page]="true" />
    </div>
  `,
})
export class FeedbackPage {
  protected readonly crumbs = computed(() => [
    { label: t('msme.feedback.page.crumbHome', 'Home'), link: '/msme/dashboard' },
    { label: t('msme.feedback.page.crumb', 'Your feedback') },
  ]);
}
