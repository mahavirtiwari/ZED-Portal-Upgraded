import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AuthService, PortalLinksService, Recaptcha, apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { ContentService, ContentTextComponent, textParts } from '../../content/content-text';
import { TextValuesService } from '../../content/text-values';
import { TextPipe, t } from '../../content/page-text';
import { ContactPerson, LookupResponse, RegistrationApi, SubmitResponse, UdyamRow } from './registration.api';
import { PublicLayout } from '../public-layout/public-layout';
import { AlertDialog, errorAlert } from '../shared/alert-dialog';

type Step = 'welcome' | 'udyam' | 'plant' | 'summary' | 'pledge' | 'success';

// Success is past the last dot, so all four show their tick.
const STEP_NUMBER: Record<Step, number> = { welcome: 0, udyam: 1, plant: 2, summary: 3, pledge: 4, success: 5 };

/**
 * New MSME registration. Port of the Udyam path of Views/Msme/Register.cshtml
 * (DisplayStep -1, 1, 2, 3, 33 and 4 plus the pledge e-mail and OTP modals).
 * Every step is validated again by the API; this page only guides the user.
 */
@Component({
  selector: 'zed-msme-register',
  imports: [FormsModule, RouterLink, Recaptcha, PublicLayout, ContentTextComponent, AlertDialog, TextPipe],
  templateUrl: './register.html',
  // 2026-11-18 (the user approved the registration design): four sheets, each under the 8 kB per-component budget.
  styleUrls: ['./register.scss', './register-steps.scss', './register-done.scss', './register-modals.scss'],
})
export class RegisterPage {
  /** Links to pages outside the portal, as the Admin set them (Admin → Links). */
  protected readonly links = inject(PortalLinksService);
  private readonly api = inject(RegistrationApi);
  private readonly auth = inject(AuthService);
  private readonly captcha = viewChild(Recaptcha);
  private readonly content = inject(ContentService);
  /** 2026-12-18: {{RewardAmount}} of the success text (Master → Payments). */
  protected readonly textValues = inject(TextValuesService);

  protected readonly step = signal<Step>('welcome');
  protected readonly stepNumber = computed(() => STEP_NUMBER[this.step()]);
  /**
   * The stepper's labels (V4 2026-11-08). 2026-11-18 (the user approved the registration design): each step also has a
   * small note under its label: what it asks for while still ahead, what was done once passed. 2026-12-03: the current step shows its own note too (one shared "You are here" text read wrong under the other steps once edited).
   */
  protected readonly steps = computed(() => [
    { n: 1, label: t('public.register.step1.label', 'Udyam check'), todo: t('public.register.step1.note', 'Udyam number, mobile'),
      done: t('public.register.step1.doneNote', 'Validated') },
    { n: 2, label: t('public.register.step2.label', 'Unit and activity'), todo: t('public.register.step2.note', 'Plant, NIC code'),
      done: t('public.register.step2.doneNote', 'Selected') },
    { n: 3, label: t('public.register.step3.label', 'Summary'), todo: t('public.register.step3.note', 'E-mail and details'),
      done: t('public.register.step3.doneNote', 'Confirmed') },
    { n: 4, label: t('public.register.step4.label', 'ZED Pledge'), todo: t('public.register.step4.note', 'Get your ZED ID'),
      done: t('public.register.step4.doneNote', 'Pledged') },
  ]);
  protected readonly modal = signal<'email' | 'otp' | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly modalError = signal('');
  /** Either message, in the error pop-up (over the e-mail / OTP box too). */
  protected readonly errorMessage = computed(() => {
    const text = this.modalError() || this.error();
    return text ? errorAlert(text) : null;
  });

  // Step 1
  protected registrationNo = '';
  protected mobileNo = '';
  private captchaToken = '';

  // Data from the Udyam service
  protected readonly lookup = signal<LookupResponse | null>(null);
  protected readonly basic = computed<UdyamRow>(() => this.lookup()?.basicDetails ?? {});

  // Step 2
  protected readonly plantIndex = signal<number | null>(null);
  protected readonly activityIndex = signal<number | null>(null);
  /** New (2026-11-07): the server marks a registered plant with its ZED ID (partly hidden); null when it is free. */
  protected registeredZedId(plant: UdyamRow): string | null {
    const v = plant['V4RegisteredZedId'];
    return typeof v === 'string' ? v : null;
  }

  /**
   * 2026-11-19 (the user): the server marks a plant whose unit name in Udyam is blank or a placeholder (N/A, NA, 1, 2, ...);
   * it cannot be chosen until the name is corrected on the Udyam portal.
   */
  protected badUnitName(plant: UdyamRow): boolean {
    const v = plant['V4UnitNameRefused'];
    return typeof v === 'string' && v.trim() !== '';
  }

  /** The plant can be chosen: not registered already and with a proper unit name. */
  protected plantOpen(plant: UdyamRow): boolean {
    return this.registeredZedId(plant) === null && !this.badUnitName(plant);
  }

  /** New (2026-11-07): why an activity cannot be registered (the scheme does not cover it); null when it can. */
  protected notEligible(activity: UdyamRow): string | null {
    const v = activity['V4NotEligible'];
    return typeof v === 'string' && v.trim() ? v : null;
  }

  protected readonly selectedPlant = computed(() => this.pick(this.lookup()?.plants, this.plantIndex()));
  protected readonly selectedActivity = computed(() => this.pick(this.lookup()?.activities, this.activityIndex()));

  // Contact person, e-mail and OTP. 2026-12-03 (the product owner): the e-mail pop-up is "Contact person details": name,
  // designation, mobile and the e-mail (verified by OTP; it is the pledge e-mail), all required and typed fresh (nothing from Udyam).
  protected contactName = '';
  protected contactDesignation = '';
  protected contactMobile = '';
  protected email = '';
  protected confirmEmail = '';
  protected otp = '';
  protected readonly verifiedEmail = signal('');
  /** The contact person sent with the verified e-mail (the Summary's "Contact person" card). */
  protected readonly verifiedContact = signal<ContactPerson | null>(null);
  /** The contact person last sent with an OTP (kept for Resend OTP and shown once the OTP is verified). */
  private sentContact: ContactPerson | null = null;
  protected readonly resendIn = signal(0);
  private resendTimer: ReturnType<typeof setInterval> | null = null;

  // Summary / pledge
  protected accepted = false;
  protected readonly pledgeReady = signal(false);
  protected readonly result = signal<SubmitResponse | null>(null);

  /** The pledge (Admin → Texts), faded in line by line: one <p> per line. Nothing while loading or when hidden. */
  protected readonly pledgeLines = computed(() => {
    const pledge = this.content.text('msme.registration.pledge');
    return pledge?.enabled ? textParts(pledge.html, 'p') : [];
  });
  /** The pledge text could not be loaded: a message with "Try again"; the pledge button stays off until it shows. */
  protected readonly pledgeFailed = this.content.failed;
  protected readonly pledgeLoaded = this.content.loaded;
  protected retryPledge(): void {
    this.content.retry();
  }

  constructor() {
    inject(DestroyRef).onDestroy(() => this.stopResendTimer());
    this.textValues.loadPublic();
  }

  protected go(step: Step): void {
    this.error.set('');
    this.step.set(step);
    window.scrollTo(0, 0);
  }

  protected clearErrors(): void {
    this.error.set('');
    this.modalError.set('');
  }

  protected onCaptcha(token: string): void {
    this.captchaToken = token;
  }

  protected normaliseRegNo(): void {
    this.registrationNo = this.registrationNo.toUpperCase().replace(/[^A-Z0-9-]/g, '');
  }

  /** Step 1 → 2: validate with the Udyam portal. */
  protected async submitUdyam(): Promise<void> {
    this.normaliseRegNo();
    if (!/^UDYAM-[A-Z]{2}-\d{2}-\d{7}$/.test(this.registrationNo)) {
      this.error.set(t('public.register.error.udyam', 'Please enter a valid Udyam Registration Number.'));
      return;
    }
    if (!/^\d{10}$/.test(this.mobileNo)) {
      this.error.set(t('public.register.error.mobile', 'Please enter a valid 10 digit mobile number.'));
      return;
    }
    if (!this.captchaToken) {
      this.error.set(t('public.register.error.captcha', 'Invalid Captcha.'));
      return;
    }
    const res = await this.call(this.api.lookup(this.registrationNo, this.mobileNo, this.captchaToken), () => this.captcha()?.reset());
    if (!res) return;
    this.lookup.set(res);
    this.plantIndex.set(null);
    this.activityIndex.set(null);
    this.verifiedEmail.set('');
    this.verifiedContact.set(null);
    this.go('plant');
  }

  /** Step 2: plant and activity chosen → ask for the pledge e-mail. */
  protected async submitPlant(): Promise<void> {
    const p = this.plantIndex();
    const a = this.activityIndex();
    if (p === null || a === null) {
      this.error.set(t('public.register.error.plant', 'Please select the plant and its activity.'));
      return;
    }
    const ok = await this.call(this.api.selectPlant(this.lookup()!.registrationId, p, a));
    if (!ok) return;
    if (this.verifiedEmail()) {
      this.go('summary');
    } else {
      this.openEmailModal();
    }
  }

  protected openEmailModal(): void {
    this.modalError.set('');
    this.confirmEmail = '';
    this.modal.set('email');
  }

  /** Contact person pop-up → send the OTP to its e-mail. The server checks the same rules again. */
  protected async sendOtp(): Promise<void> {
    this.modalError.set('');
    const contact: ContactPerson = {
      contactPersonName: this.contactName.trim().replace(/\s+/g, ' '),
      contactPersonDesignation: this.contactDesignation.trim().replace(/\s+/g, ' '),
      contactPersonMobile: this.contactMobile.trim(),
    };
    if (!contact.contactPersonName || contact.contactPersonName.length > 150) {
      this.modalError.set(t('public.register.error.contactName', 'Please enter the contact person name.'));
      return;
    }
    if (!contact.contactPersonDesignation || contact.contactPersonDesignation.length > 150) {
      this.modalError.set(t('public.register.error.contactDesignation', 'Please enter the designation of the contact person.'));
      return;
    }
    // 2026-12-03 (the product owner): 10 digits starting 6-9, as the ZED MSME app and the server.
    if (!/^[6-9]\d{9}$/.test(contact.contactPersonMobile)) {
      this.modalError.set(t('public.register.error.contactMobile', 'Please enter a valid 10 digit mobile number of the contact person (starting with 6, 7, 8 or 9).'));
      return;
    }
    const email = this.email.trim();
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email)) {
      this.modalError.set(t('public.register.error.email', 'Please enter the valid Email ID.'));
      return;
    }
    if (email.toLowerCase() !== this.confirmEmail.trim().toLowerCase()) {
      this.modalError.set(t('public.register.error.emailMismatch', 'The two e-mail addresses do not match.'));
      return;
    }
    const ok = await this.call(this.api.sendOtp(this.lookup()!.registrationId, email, this.confirmEmail.trim(), contact), undefined, true);
    if (!ok) return;
    this.sentContact = contact;
    // A new OTP invalidates the previous verification on the server.
    this.verifiedEmail.set('');
    this.otp = '';
    this.modal.set('otp');
    this.startResendTimer();
  }

  protected async resendOtp(): Promise<void> {
    if (this.resendIn() > 0) return;
    this.modalError.set('');
    const ok = await this.call(this.api.sendOtp(this.lookup()!.registrationId, this.email.trim(), this.email.trim(), this.sentContact ?? undefined),
      undefined, true);
    if (ok) this.startResendTimer();
  }

  /** OTP modal → summary. */
  protected async verifyOtp(): Promise<void> {
    this.modalError.set('');
    if (!/^\d{6}$/.test(this.otp.trim())) {
      this.modalError.set(t('public.register.error.otp', 'Invalid OTP.'));
      return;
    }
    const ok = await this.call(this.api.verifyOtp(this.lookup()!.registrationId, this.otp.trim()), undefined, true);
    if (!ok) return;
    this.verifiedEmail.set(this.email.trim());
    this.verifiedContact.set(this.sentContact);
    this.modal.set(null);
    this.stopResendTimer();
    this.go('summary');
  }

  /** Summary → pledge. The pledge button unlocks after the text has faded in (5 s, as before). */
  protected toPledge(): void {
    if (!this.verifiedEmail()) {
      this.openEmailModal();
      return;
    }
    if (!this.accepted) {
      this.error.set(t('public.register.error.invalidData', 'Please enter the valid data.'));
      return;
    }
    this.pledgeReady.set(false);
    this.go('pledge');
    setTimeout(() => this.pledgeReady.set(true), 5000);
  }

  /** "I/WE PLEDGE" → create the registration. */
  protected async takePledge(): Promise<void> {
    if (!this.pledgeReady() || !this.pledgeLoaded()) return;
    const res = await this.call(this.api.submit(this.lookup()!.registrationId));
    if (!res) return;
    this.result.set(res);
    await this.auth.refresh().catch(() => undefined);
    this.go('success');
  }

  protected plantAddress(p: UdyamRow | null): string {
    if (!p) return '';
    const parts = p['PAddress']
      ? [p['PAddress'], p['DISTRICT_NAME'], p['state_name'], p['PPin']]
      : [p['PFlat'], p['PBuilding'], p['PRoad'], p['PArea'], p['PCity'], p['DISTRICT_NAME'], p['state_name'], p['PPin']];
    return parts.filter((x) => x && x.trim()).join(', ');
  }

  protected enterpriseInitial(type: string | undefined): string {
    return type === 'Small' ? 'S' : 'M';
  }

  private pick(rows: UdyamRow[] | undefined, i: number | null): UdyamRow | null {
    return rows && i !== null && i >= 0 && i < rows.length ? rows[i] : null;
  }

  /** Runs a request with the busy overlay; shows the API message on failure. 410 means the server session expired. */
  private async call<T>(req: Observable<T>, onError?: () => void, inModal = false): Promise<T | null> {
    this.busy.set(true);
    (inModal ? this.modalError : this.error).set('');
    try {
      return await firstValueFrom(req);
    } catch (err) {
      onError?.();
      if (err instanceof HttpErrorResponse && err.status === 410) {
        this.modal.set(null);
        this.lookup.set(null);
        this.go('udyam');
        this.error.set(apiErrorMessage(err));
      } else if (inModal) {
        this.modalError.set(apiErrorMessage(err));
      } else {
        this.error.set(apiErrorMessage(err));
      }
      return null;
    } finally {
      this.busy.set(false);
    }
  }

  private startResendTimer(): void {
    this.stopResendTimer();
    this.resendIn.set(60);
    this.resendTimer = setInterval(() => {
      this.resendIn.update((s) => Math.max(0, s - 1));
      if (this.resendIn() === 0) this.stopResendTimer();
    }, 1000);
  }

  private stopResendTimer(): void {
    if (this.resendTimer) clearInterval(this.resendTimer);
    this.resendTimer = null;
  }
}
