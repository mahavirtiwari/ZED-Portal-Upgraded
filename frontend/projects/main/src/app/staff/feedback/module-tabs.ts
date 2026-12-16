import { Component, input, output } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';

/** The four modules of the Feedback and Ratings pages, in their order. */
export const FEEDBACK_MODULES = ['Certification', 'Handholding', 'Surveillance', 'Incentives'] as const;

/** A module's name on the pages (Admin → Texts). */
export function feedbackModuleLabel(module: string | null | undefined): string {
  switch (module) {
    case 'Certification': return t('staff.feedback.module.certification', 'Certification');
    case 'Handholding': return t('staff.feedback.module.handholding', 'Handholding');
    case 'Surveillance': return t('staff.feedback.module.surveillance', 'Surveillance');
    case 'Incentives': return t('staff.feedback.module.incentives', 'Incentives');
    default: return module ?? '';
  }
}

/**
 * 2026-12-11 (the user: "master admin, agency, consultant, they can see only their respective tab, design accordingly", approved
 * mock-up): the module tabs of the Feedback and Ratings pages. The server gives each login its tabs (the Admin all four, every other
 * login its own module's) and refuses any other; one tab still shows, so the login sees which module the page is about.
 */
@Component({
  selector: 'zed-feedback-module-tabs',
  imports: [TextPipe],
  template: `
    <div class="fm-tabs" role="tablist" [attr.aria-label]="'Modules' | t: 'staff.feedback.moduleTabsAria'">
      @for (m of modules(); track m) {
        <button type="button" role="tab" class="fm-tab" [class.active]="m === selected()" [attr.aria-selected]="m === selected()" (click)="pick.emit(m)">{{ label(m) }}</button>
      }
    </div>
  `,
  styles: `
    .fm-tabs { display: flex; flex-wrap: wrap; gap: 6px; margin-bottom: 12px; }
    .fm-tab { border: 1px solid #b8d3d5; background: #fff; color: var(--zt-dark); border-radius: 8px; padding: 7px 16px; font-size: 13px; font-weight: 600; }
    .fm-tab.active { background: var(--zt-dark); border-color: var(--zt-dark); color: #fff; }
    .fm-tab:focus-visible { outline: 2px solid var(--zt-dark); outline-offset: 2px; }
  `,
})
export class FeedbackModuleTabs {
  readonly modules = input<readonly string[]>([]);
  readonly selected = input<string>('');
  readonly pick = output<string>();

  protected label(m: string): string {
    return feedbackModuleLabel(m);
  }
}
