import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/** The values of the {{placeholders}} in the texts (api/msme/dashboard/text-values, api/public/text-values). */
export interface TextValues {
  /** For every text: DesktopCertified, VisitNote, RewardAmount. */
  common: Record<string, string>;
  /** Per level code: Level, Parameters and, once signed in, the unit's Fee. */
  levels: Record<string, Record<string, string>>;
}

/** Shown before the values arrive or when the server has none: plain words instead of an empty gap. */
export const TEXT_VALUE_DEFAULTS: Readonly<Record<string, string>> = {
  Parameters: 'the listed',
  Fee: 'as shown at payment',
  RewardAmount: 'as shown at payment',
};

/**
 * 2026-12-18 (Admin review): the texts that used to carry fixed numbers ("This level has 5 parameters", "Rs. 10,000/-",
 * "Bronze level applicants will receive certification after this step") now carry {{placeholders}} the server fills from
 * the Admin's settings (Questionnaire, Master → Payments, Certification Levels). Loaded once per visit: the unit's own values
 * after sign-in, the general ones before it. An Admin text (Admin → Texts) is filled the same way.
 */
@Injectable({ providedIn: 'root' })
export class TextValuesService {
  private readonly http = inject(HttpClient);
  private readonly values = signal<TextValues | null>(null);
  private loading: Promise<void> | null = null;
  private signedIn = false;

  /** Loads the signed-in unit's values (the MSME pages). */
  loadUnit(): void {
    if (this.loading && this.signedIn) return;
    this.signedIn = true;
    this.loading = this.fetch('/api/msme/dashboard/text-values');
  }

  /** Loads the general values (the pages before sign-in). */
  loadPublic(): void {
    if (this.loading) return;
    this.loading = this.fetch('/api/public/text-values');
  }

  /** The values for every text. */
  common(): Record<string, string> {
    return { ...TEXT_VALUE_DEFAULTS, ...(this.values()?.common ?? {}) };
  }

  /** The values of a level's texts (with the common ones). */
  level(code: string): Record<string, string> {
    const v = this.values();
    const own = Object.entries(v?.levels ?? {}).find(([k]) => k.toLowerCase() === code.toLowerCase())?.[1] ?? {};
    return { ...TEXT_VALUE_DEFAULTS, ...(v?.common ?? {}), ...own };
  }

  private fetch(url: string): Promise<void> {
    return firstValueFrom(this.http.get<TextValues>(url))
      .then((v) => this.values.set(v))
      .catch(() => undefined);
  }
}
