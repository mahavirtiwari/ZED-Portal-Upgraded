import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { CertifiedLevel, DocumentsApi, Guideline, Invoice, MyDocuments } from './documents.api';
import { allLevels, levelLogo, levelMode, levelName } from '../shared/levels';
import { PageHead } from '../shared/page-head';
import { TextPipe, t } from '../../content/page-text';
import { reportRoute } from '../../report/report.api';

/** The colour of a card's top edge: the level's, teal for the pledge. */
type Tone = 'pledge' | 'bronze' | 'silver' | 'gold' | 'zedx' | 'teal';

interface CertificateItem {
  label: string;
  url: string | null;
  /** 2026-11-15: the level's assessment report page (View, a new tab), next to its certificate. */
  report?: boolean;
  /** The one-line description under the title. */
  detail: string;
  /** 2026-11-18 (the user's applicant designs): the third line ("Issued 13 Nov 2026", "Valid till ...", "Generated ...", the ZED ID); '' when not known. */
  meta: string;
  /** 2026-11-18: a certificate within its validity (the green VALID badge). */
  valid?: boolean;
  /** 2026-12-17: a lower level's certificate once a higher level is certified (the grey UPGRADED badge, never VALID). */
  upgraded?: boolean;
  /** 2026-12-18 (Admin review V1): an expired, suspended or withdrawn certificate (its badge instead of VALID or UPGRADED). */
  ended?: 'expired' | 'suspended' | 'withdrawn';
  tone: Tone;
}

/** The filter chips (2026-11-17, the user's design): All / Certificates / Reports / Guidelines, and Invoices when there are any. */
type Filter = 'all' | 'cert' | 'report' | 'guide' | 'inv';

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** 2026-11-18 (the user's applicant designs): "2026-11-13" as "13 Nov 2026"; '' when it is not such a date. */
export function shortDate(iso: string | null | undefined): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso ?? '');
  if (!m || +m[2] < 1 || +m[2] > 12) return '';
  return `${+m[3]} ${MONTHS[+m[2] - 1]} ${m[1]}`;
}

/** Today as yyyy-MM-dd (local), to compare with the validity dates. */
function todayIso(now = new Date()): string {
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`;
}

/**
 * 2026-11-18 (the user's applicant designs): a level's name on its cards, with the Admin's "ZedId" (any case and spacing)
 * written as the design writes it, "ZED ID".
 */
export function documentLevelName(code: string): string {
  const name = levelName(code);
  return /^zed[\s_-]*id$/i.test(name.trim()) ? 'ZED ID' : name;
}

/** A level's place in the Admin's order (Bronze 10 ... ZED-X 40); null for a code that is not a level. */
const levelOrder = (code: string): number | null => allLevels().find((l) => l.code.toLowerCase() === code.toLowerCase())?.orderNo ?? null;

/** The ZED ID level (the Admin's "ZedId"): its certificate's third line is the unit's ZED ID. */
const isZedIdLevel = (code: string): boolean => /^zed[\s_-]*id$/i.test(code.trim());

/**
 * My Documents: certificates and reports as cards, invoices/receipts and guidelines as lists. Port of
 * Views/Msme/MyDocuments.cshtml; 2026-11-17 (the user's design): search, filter chips and a locked card for the next level;
 * 2026-11-18 (the user's applicant designs): each card's third line (issue date, validity, generated date, ZED ID), the VALID
 * badge, the design's sizes. No "Download all (ZIP)", Share or Verify QR (the user's decision).
 */
@Component({
  selector: 'zed-msme-documents',
  imports: [RouterLink, PageHead, TextPipe],
  templateUrl: './documents.html',
  styleUrl: './documents.scss',
})
export class DocumentsPage {
  private readonly api = inject(DocumentsApi);

  protected readonly loading = signal(true);
  protected readonly error = signal('');
  private readonly docs = signal<MyDocuments | null>(null);
  protected readonly query = signal('');
  protected readonly filter = signal<Filter>('all');
  protected readonly levelLogo = levelLogo;
  protected readonly crumbs = computed(() => [{ label: t('msme.documents.crumb.home', 'Home'), link: '/msme/dashboard' }, { label: t('msme.documents.crumb.documents', 'My Documents') }]);

  /** Only the guidelines that can be opened: a document whose file is not on the server (no path, no video) is left out. */
  protected readonly guidelines = computed(() => (this.docs()?.Guidelines ?? []).filter((g) => !!g.VideoUrl || !!g.DocumentPath));
  protected readonly invoices = computed(() => this.docs()?.Invoices ?? []);

  /** Pledge always; every Bronze/Silver/Gold held, a lower one marked upgraded; ZED-X. (MSME KAWACH's WASH and webinar certificates were removed.) */
  protected readonly certificates = computed<CertificateItem[]>(() => {
    const d = this.docs();
    const c = d?.Certificates?.[0];
    const unit = d?.Unit?.[0];
    const pledgeOn = shortDate(unit?.PledgeOn);
    // V4: the pledge certificate is drawn when asked for, so it is always there (its page has DOWNLOAD PDF).
    const items: CertificateItem[] = [{
      label: t('msme.documents.pledge.title', 'Pledge Certificate'), url: '/msme/pledge-certificate', detail: t('msme.documents.pledge.note', 'Certificate of the ZED Pledge'),
      meta: pledgeOn ? t('msme.documents.pledge.issuedNote', 'Issued {date}', { date: pledgeOn }) : '', tone: 'pledge',
    }];
    // 2026-12-17 (e2e): each rejected application's report (the rejection mail links to it), after the certified ones.
    const rejected: CertificateItem[] = (d?.Rejected ?? []).filter((r) => !!r.RecordId && !!r.Level).map((r) => {
      const on = shortDate(r.RejectedOn);
      return {
        label: t('msme.documents.card.reportTitle', '{level} Assessment Report', { level: documentLevelName(r.Level) }),
        url: reportRoute({ kind: 'assessment', level: r.Level, record: r.RecordId }), report: true,
        detail: t('msme.documents.card.rejectedReportNote', 'Application not certified (rejected)'),
        meta: on ? t('msme.documents.card.rejectedOnNote', 'Rejected {date}', { date: on }) : '', tone: this.tone(r.Level),
      };
    });
    if (!c) return [...items, ...rejected];
    const today = todayIso();
    // 2026-12-17 (the user's rule): once a higher level is certified, no lower level's certificate is active. Its card,
    // report and file stay (every certificate held is listed); it shows UPGRADED and "Upgraded to <level>" instead of VALID.
    const held: [string, string][] = [];
    if (c.Gold) held.push(['Gold', c.Gold]);
    if (c.Silver) held.push(['Silver', c.Silver]);
    if (c.Bronze) held.push(['Bronze', c.Bronze]);
    // ZED-X and the levels the Admin added (2026-11-08): a separate track each, besides Bronze/Silver/Gold.
    // 2026-12-13 (code review): only a file link; the procedure's own ZedId column (the unit's ZED ID, no path) is not a certificate.
    for (const [code, url] of Object.entries(c)) {
      if (url && typeof url === 'string' && url.includes('/') && !['Pledge', 'Bronze', 'Silver', 'Gold'].includes(code)) held.push([code, url]);
    }
    const top = held.reduce<string | null>((a, [code]) => (levelOrder(code) ?? -1) > (a ? levelOrder(a) ?? -1 : -1) ? code : a, null);
    const add = (code: string, url: string) => {
      const tone = this.tone(code);
      const label = documentLevelName(code);
      const dates: CertifiedLevel | undefined = (d?.Certified ?? []).find((x) => x.Level?.toLowerCase() === code.toLowerCase());
      const validTill = shortDate(dates?.ValidTill);
      const certified = shortDate(dates?.CertifiedOn);
      const order = levelOrder(code);
      const upgraded = !!top && top !== code && order !== null && order < (levelOrder(top) ?? -1);
      // 2026-12-18 (Admin review V1): the server's status (the validity rule: the date, and the phase for suspended / withdrawn);
      // an older server sends none (no badge past ValidTill, as before).
      const status = (dates?.Status ?? '').toUpperCase();
      const ended: CertificateItem['ended'] = status === 'WITHDRAWN' ? 'withdrawn' : status === 'SUSPENDED' ? 'suspended'
        : status === 'EXPIRED' ? 'expired' : undefined;
      const upOn = upgraded ? shortDate((d?.Certified ?? []).find((x) => x.Level?.toLowerCase() === top!.toLowerCase())?.CertifiedOn) : '';
      const meta = upgraded
        ? upOn ? t('msme.documents.card.upgradedOnNote', 'Upgraded to {level} on {date}', { level: documentLevelName(top!), date: upOn })
          : t('msme.documents.card.upgradedNote', 'Upgraded to {level}', { level: documentLevelName(top!) })
        : isZedIdLevel(code) && unit?.ZedId ? unit.ZedId : validTill ? t('msme.documents.card.validTillNote', 'Valid till {date}', { date: validTill }) : '';
      items.push({ label: t('msme.documents.card.certificateTitle', '{level} Certificate', { level: label }), url,
        detail: t('msme.documents.card.certificateNote', 'ZED certification certificate'), meta,
        valid: !upgraded && !ended && !!validTill && dates!.ValidTill >= today, upgraded: upgraded && !ended, ended, tone });
      // 2026-12-17 (renewal): the copy kept while the level is renewed has its report under its own record.
      const record = dates?.RecordId && unit?.ZedId && dates.RecordId.toLowerCase() !== unit.ZedId.toLowerCase() ? dates.RecordId : undefined;
      items.push({
        label: t('msme.documents.card.reportTitle', '{level} Assessment Report', { level: label }), url: reportRoute({ kind: 'assessment', level: code, record }), report: true,
        detail: (dates?.Desktop ?? levelMode(code) === 'Desktop') ? t('msme.documents.card.desktopReportNote', 'Desktop verification report') : t('msme.documents.card.reportNote', 'Assessment report'),
        meta: certified ? t('msme.documents.card.generatedNote', 'Generated {date}', { date: certified }) : '', tone,
      });
    };
    for (const [code, url] of held) add(code, url);
    return [...items, ...rejected];
  });

  /** The next level the unit can apply for (by the Admin's level order, enabled levels only), for the locked card; null at the top. */
  protected readonly nextLevel = computed<{ code: string; after: string } | null>(() => {
    const d = this.docs();
    if (!d) return null;
    const c = d.Certificates?.[0];
    // 2026-12-17 (the user's rule): the level after the highest held one, ZED-X included; nothing lower (ZED-X held: none).
    // The highest is the payment step's own (Highest: not EXPIRED or WITHDRAWN); the certificate files when it is not sent.
    const highest = d.Highest?.[0]?.Level ?? null;
    // 2026-12-18 (Admin review, F7): by the Admin's order (Administration → Certification Levels), added levels included,
    // and only an enabled level is suggested.
    const levels = [...allLevels()].sort((a, b) => a.orderNo - b.orderNo);
    const files = c as Record<string, unknown> | undefined;
    const held = highest ?? [...levels].reverse().find((l) => files?.[l.code])?.code ?? null;
    const heldOrder = held === null ? null : levelOrder(held);
    if (held !== null && heldOrder === null) return null;
    const next = levels.find((l) => l.isEnabled !== false && (heldOrder === null || l.orderNo > heldOrder));
    return next ? { code: next.code, after: levelName(next.code) } : null;
  });

  private readonly q = computed(() => this.query().trim().toLowerCase());
  private matches(...texts: (string | null | undefined)[]): boolean {
    const q = this.q();
    return !q || texts.some((x) => (x ?? '').toLowerCase().includes(q));
  }
  private shows(f: Filter): boolean {
    return this.filter() === 'all' || this.filter() === f;
  }

  protected readonly counts = computed(() => {
    const certs = this.certificates();
    const n = { cert: certs.filter((c) => !c.report).length, report: certs.filter((c) => c.report).length, guide: this.guidelines().length, inv: this.invoices().length };
    return { ...n, all: n.cert + n.report + n.guide + n.inv };
  });

  /** The chips: All always, the others when they have a document. */
  protected readonly chips = computed(() => {
    const n = this.counts();
    const list: { id: Filter; label: string; count: number }[] = [
      { id: 'all', label: t('msme.documents.chip.all', 'All'), count: n.all },
      { id: 'cert', label: t('msme.documents.chip.certificates', 'Certificates'), count: n.cert },
      { id: 'report', label: t('msme.documents.chip.reports', 'Reports'), count: n.report },
      { id: 'guide', label: t('msme.documents.chip.guidelines', 'Guidelines'), count: n.guide },
      { id: 'inv', label: t('msme.documents.chip.invoices', 'Invoices'), count: n.inv },
    ];
    return list.filter((c) => c.id === 'all' || c.count > 0);
  });

  protected readonly shownCards = computed(() =>
    this.certificates().filter((c) => this.shows(c.report ? 'report' : 'cert') && this.matches(c.label, c.detail, c.meta)));
  protected readonly showLocked = computed(() => !!this.nextLevel() && this.shows('cert') && !this.q());
  protected readonly shownInvoices = computed(() =>
    this.shows('inv') ? this.invoices().filter((i) => this.matches(this.invoiceLabel(i), this.invoiceDetail(i))) : []);
  protected readonly shownGuidelines = computed(() =>
    this.shows('guide') ? this.guidelines().filter((g: Guideline) => this.matches(g.DocumentName, g.Description)) : []);
  protected readonly nothingShown = computed(() =>
    !this.shownCards().length && !this.showLocked() && !this.shownInvoices().length && !this.shownGuidelines().length);

  constructor() {
    this.load();
  }

  protected invoiceLabel(inv: Invoice): string {
    const parts = [`${inv.ModuleName ?? ''} - ${inv.Certification ?? ''}`];
    if (inv.ModuleName === 'HANDHOLDING' && inv.MileStoneNo) parts.push(t('msme.documents.invoice.milestoneLabel', 'milestone {number}', { number: inv.MileStoneNo }));
    if ((inv.ModuleName === 'ZED' || inv.ModuleName === 'SURVEILLANCE') && inv.SubModuleName) parts.push(inv.SubModuleName);
    if (inv.DocumentType) parts.push(inv.DocumentType);
    return parts.join(' ');
  }

  protected invoiceDetail(inv: Invoice): string {
    return inv.TadaInvoiceNo
      ? t('msme.documents.invoice.numberNote', '{type} no. {number}', { type: inv.DocumentType || t('msme.documents.invoice.documentLabel', 'Document'), number: inv.TadaInvoiceNo })
      : '';
  }

  /** A guideline file's type badge: its extension (PDF, DOCX, ...), else FILE. */
  protected fileType(url: string | null | undefined): string {
    const m = /\.([a-z0-9]{2,5})(?:[?#].*)?$/i.exec(url ?? '');
    return m ? m[1].toUpperCase() : t('msme.documents.fileTag', 'FILE');
  }

  /** PDFs open in a new tab; other guideline files (docx, xlsx, ...) just download. */
  protected target(url: string): string | null {
    return /\.pdf$/i.test(url) || !url.startsWith('/') ? '_blank' : null;
  }

  private tone(code: string): Tone {
    const c = code.toLowerCase();
    return c === 'bronze' || c === 'silver' || c === 'gold' || c === 'zedx' ? c : 'teal';
  }

  private async load(): Promise<void> {
    try {
      this.docs.set(await firstValueFrom(this.api.get()));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
