import { Component, computed, input, output } from '@angular/core';
import { t } from '../../content/page-text';
import { ConfirmAsk, ConfirmDialog, ConfirmResult } from '../confirm-dialog';

/** What a reason pop-up asks for: block or unblock a login. */
export interface ReasonAsk {
  action: 'block' | 'unblock';
  userId: string;
  userName: string | null;
  /**
   * 2026-12-21 (the user chose option B): an unblock that resumes this stopped sector of an agency (new cases of the sector come
   * again) instead of unblocking its login.
   */
  sector?: string | null;
}

/**
 * 2026-11-16 (the user): the reason for blocking or unblocking a login, which is recorded in its history and e-mailed to
 * the user. Used for every unblock (agencies, assessors, consultants, surveillance logins, User Management, the NEFT
 * Admin) and for the blocks of User Management and the NEFT Admin (the other pages keep their own block pop-up).
 * 2026-11-17 (staff redesign): a wrapper of the shared confirmation pop-up (<code>zed-confirm-dialog</code>), same texts.
 */
@Component({
  selector: 'zed-reason-dialog',
  imports: [ConfirmDialog],
  template: `<zed-confirm-dialog [ask]="confirm()" [busy]="busy()" [failed]="failed()" inputId="reason-dialog-text"
                                 (confirmed)="confirmed.emit($event)" (decided)="decided.emit($event)" (cancel)="cancel.emit()" />`,
})
export class ReasonDialog {
  readonly ask = input.required<ReasonAsk>();
  readonly busy = input(false);
  /** The server's refusal, shown in the pop-up. */
  readonly failed = input('');
  readonly confirmed = output<string>();
  /** 2026-12-10: with the block's period (<code>block</code>) on a block. */
  readonly decided = output<ConfirmResult>();
  readonly cancel = output<void>();

  protected readonly confirm = computed<ConfirmAsk>(() => {
    const a = this.ask();
    const block = a.action === 'block';
    const name = a.userName || a.userId;
    if (!block && a.sector) {
      const v = { name, sector: a.sector };
      return {
        title: t('staff.userLists.reason.resumeTitle', 'Resume {sector} cases for {name}', v),
        message: t('staff.userLists.reason.resumeMessage', 'New {sector} cases can be allotted to it again. The reason is kept in its history and e-mailed to the SPOC.', v),
        confirmLabel: t('staff.userLists.reason.resumeButton', 'Resume {sector} cases', v),
        reason: { label: t('staff.userLists.reason.reasonLabel', 'Reason'),
          placeholder: t('staff.userLists.reason.resumePlaceholder', 'Why {sector} cases are resumed', v), maxLength: 2000 },
      };
    }
    return {
      title: block ? t('staff.userLists.reason.blockTitle', 'Block {name}', { name }) : t('staff.userLists.reason.unblockTitle', 'Unblock {name}', { name }),
      message: block
        ? t('staff.userLists.reason.blockMessageDuration', 'The login cannot sign in while it is blocked. The reason and the period are kept in its history and e-mailed to the user.')
        : t('staff.userLists.reason.unblockMessage', 'The login can sign in again with its existing password. The reason is kept in its history and e-mailed to the user.'),
      confirmLabel: block ? t('staff.userLists.reason.blockButton', 'Block') : t('staff.userLists.reason.unblockButton', 'Unblock'),
      danger: block,
      // 2026-12-10: how long the block lasts.
      duration: block,
      reason: {
        label: t('staff.userLists.reason.reasonLabel', 'Reason'),
        placeholder: block ? t('staff.userLists.reason.blockPlaceholder', 'Why the login is blocked') : t('staff.userLists.reason.unblockPlaceholder', 'Why the login is unblocked'),
        maxLength: 2000,
      },
    };
  });
}
