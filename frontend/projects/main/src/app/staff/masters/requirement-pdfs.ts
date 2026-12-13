import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, ElementRef, computed, inject, input, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ParameterLevel } from './masters.api';
import { MultiSelect, MultiSelectOption } from '../users/multi-select';
import { ConfirmService } from '../confirm-dialog';
import { blobErrorMessage } from '../excel-tools';
import { TextPipe, t } from '../../content/page-text';

/** An uploaded Certification Requirements PDF (api/staff/requirement-pdfs). */
export interface RequirementPdfRow {
  id: string;
  title: string;
  fileName: string;
  levels: string[];
  nicSectors: string[];
  uploadedBy: string | null;
  uploadedOn: string;
  fileFound: boolean;
}

const API = '/api/staff/requirement-pdfs';

/**
 * 2026-12-03 (the product owner: "We are not able to download PDF file. Please keep provision in admin to upload for the same
 * and generate one designed PDF ... The upload is for certification level wise and sector wise with multiple selection"):
 * Masters → Parameters (ZED Certification only), the PDF the ZED MSME app's "Open PDF" opens on the Certification Requirements
 * screen. The Admin uploads PDFs for one or more levels and NIC sectors (none = every sector); the app opens the newest one
 * for the unit's level and sector, else the PDF the portal draws from the questionnaire, which the Admin downloads here.
 */
@Component({
  selector: 'zed-requirement-pdfs',
  imports: [FormsModule, DatePipe, MultiSelect, TextPipe],
  template: `
    <section class="rp" aria-labelledby="rp-title">
      <div class="rp-head">
        <div>
          <h4 id="rp-title" class="registration-title">{{ 'Certification Requirements PDF (ZED MSME app)' | t: 'staff.requirementPdfs.title' }}</h4>
          <p class="page-sub">{{ 'Open PDF on the Certification Requirements screen of the ZED MSME app opens the newest PDF uploaded below for the level and NIC sector of the unit. Without one, the app gets the designed PDF drawn from the questionnaire: parameters, requirements, purpose, benefits, checkpoints, evidence and action items.' | t: 'staff.requirementPdfs.sub' }}</p>
        </div>
        <div class="rp-gen">
          <label for="rp-gen-sector">{{ 'Designed PDF for' | t: 'staff.requirementPdfs.designed.sector.label' }}</label>
          <select id="rp-gen-sector" class="form-select" [(ngModel)]="designedSector">
            <option value="">{{ 'All NIC sectors' | t: 'staff.requirementPdfs.designed.sector.all' }}</option>
            @for (o of sectorOptions(); track o.value) { <option [value]="o.value">{{ o.label }}</option> }
          </select>
          <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="downloadDesigned()">
            {{ 'Download designed PDF ({level})' | t: 'staff.requirementPdfs.designed.button' : { level: levelName() } }}</button>
        </div>
      </div>

      <form class="rp-form" (ngSubmit)="save()" novalidate>
        <div class="rp-field">
          <label for="rp-title-input">{{ 'Title' | t: 'staff.requirementPdfs.form.title.label' }}<span class="req">*</span></label>
          <input id="rp-title-input" name="title" class="form-control" maxlength="150" [(ngModel)]="title" />
        </div>
        @if (!editingId()) {
          <div class="rp-field">
            <label for="rp-file">{{ 'PDF file (up to 20 MB)' | t: 'staff.requirementPdfs.form.file.label' }}<span class="req">*</span></label>
            <input #rpFile id="rp-file" type="file" class="form-control" accept="application/pdf,.pdf" (change)="choose($event)" />
          </div>
        }
        <div class="rp-field">
          <zed-multi-select variant="chips" inputId="rp-levels" [heading]="'Certification levels' | t: 'staff.requirementPdfs.form.levels.label'" [required]="true"
                            [placeholder]="'Type to add a level' | t: 'staff.requirementPdfs.form.levels.placeholder'" [options]="levelOptions()" [(value)]="levels" />
        </div>
        <div class="rp-field">
          <zed-multi-select variant="chips" inputId="rp-sectors" [heading]="'NIC sectors' | t: 'staff.requirementPdfs.form.sectors.label'"
                            [placeholder]="'Type to add a sector' | t: 'staff.requirementPdfs.form.sectors.placeholder'" [options]="sectorOptions()" [(value)]="sectors" />
          <small class="muted">{{ 'None chosen: every sector.' | t: 'staff.requirementPdfs.form.sectors.note' }}</small>
        </div>
        <div class="rp-actions">
          <button type="submit" class="btn btn-primary" [disabled]="busy()">{{ editingId()
            ? ('Save changes' | t: 'staff.requirementPdfs.form.save.button')
            : ('Upload PDF' | t: 'staff.requirementPdfs.form.upload.button') }}</button>
          @if (editingId()) { <button type="button" class="btn btn-secondary" (click)="reset()">{{ 'Cancel' | t: 'staff.requirementPdfs.form.cancel.button' }}</button> }
        </div>
      </form>
      @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
      @if (success()) { <div class="alert alert-success" role="status">{{ success() }}</div> }

      <div class="table-responsive">
        <table class="table rp-table">
          <thead><tr>
            <th>{{ 'Title' | t: 'staff.requirementPdfs.column.title' }}</th>
            <th>{{ 'Levels' | t: 'staff.requirementPdfs.column.levels' }}</th>
            <th>{{ 'NIC sectors' | t: 'staff.requirementPdfs.column.sectors' }}</th>
            <th>{{ 'Uploaded' | t: 'staff.requirementPdfs.column.uploaded' }}</th>
            <th class="text-end">{{ 'Actions' | t: 'staff.requirementPdfs.column.actions' }}</th>
          </tr></thead>
          <tbody>
            @for (p of rows(); track p.id) {
              <tr>
                <td>{{ p.title }}@if (!p.fileFound) { <span class="badge bg-warning text-dark">{{ 'File missing' | t: 'staff.requirementPdfs.row.missing' }}</span> }</td>
                <td>@for (l of p.levels; track l) { <span class="zed-chip">{{ levelLabel(l) }}</span> }</td>
                <td>@if (p.nicSectors.length) { @for (s of p.nicSectors; track s) { <span class="zed-chip">{{ s }}</span> } }
                  @else { <span class="muted">{{ 'All sectors' | t: 'staff.requirementPdfs.row.allSectors' }}</span> }</td>
                <td>{{ p.uploadedOn | date: 'dd MMM yyyy, HH:mm' }}<small class="muted d-block">{{ p.uploadedBy }}</small></td>
                <td class="text-end rp-row-actions">
                  <button type="button" class="btn btn-sm btn-outline-primary" [disabled]="!p.fileFound || busy()" (click)="view(p)">{{ 'View' | t: 'staff.requirementPdfs.row.view' }}</button>
                  <button type="button" class="btn btn-sm btn-outline-primary" [disabled]="busy()" (click)="edit(p)">{{ 'Edit' | t: 'staff.requirementPdfs.row.edit' }}</button>
                  <button type="button" class="btn btn-sm btn-outline-danger" [disabled]="busy()" (click)="remove(p)">{{ 'Remove' | t: 'staff.requirementPdfs.row.remove' }}</button>
                </td>
              </tr>
            } @empty {
              <tr><td colspan="5" class="muted">{{ 'No PDF uploaded yet: every unit gets the designed PDF.' | t: 'staff.requirementPdfs.empty' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
    </section>
  `,
  styles: `
    .rp { margin-top: 28px; padding-top: 18px; border-top: 1px solid #dfe9ea; }
    .rp-head { display: flex; flex-wrap: wrap; gap: 16px; justify-content: space-between; align-items: flex-end; }
    .rp-head > div:first-child { flex: 1 1 420px; }
    .rp-gen { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
    .rp-gen label { font-weight: 600; font-size: 13px; }
    .rp-gen .form-select { width: auto; max-width: 320px; }
    .rp-form { display: grid; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); gap: 12px 16px; margin: 14px 0; align-items: start; }
    .rp-field label { display: block; font-weight: 600; font-size: 13px; margin-bottom: 4px; }
    .rp-field small { font-size: 12px; }
    .rp-actions { display: flex; gap: 8px; align-items: flex-end; flex-wrap: wrap; }
    .req { color: #c0392b; margin-left: 2px; }
    .rp-table td { vertical-align: top; overflow-wrap: anywhere; }
    .rp-table .zed-chip { margin: 0 4px 4px 0; }
    .rp-row-actions { white-space: nowrap; }
    .rp-row-actions .btn { margin-left: 4px; }
  `,
})
export class RequirementPdfs {
  private readonly http = inject(HttpClient);
  private readonly confirms = inject(ConfirmService);

  /** The level shown on the Parameters page (its designed PDF). */
  readonly level = input.required<string>();
  readonly levelName = input.required<string>();
  readonly allLevels = input<ParameterLevel[]>([]);
  readonly sectorOptions = input<MultiSelectOption[]>([]);

  protected readonly levelOptions = computed(() => this.allLevels().map((l) => ({ value: l.code, label: l.name })));
  protected readonly rows = signal<RequirementPdfRow[]>([]);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected readonly editingId = signal<string | null>(null);
  protected designedSector = '';
  protected title = '';
  protected levels: string[] = [];
  protected sectors: string[] = [];
  private file: File | null = null;
  /** 2026-12-13 (Admin audit follow-up): the file box, cleared with the form (it kept showing the uploaded file). */
  private readonly fileInput = viewChild<ElementRef<HTMLInputElement>>('rpFile');

  constructor() {
    void this.load();
  }

  protected levelLabel(code: string): string {
    return this.allLevels().find((l) => l.code.toLowerCase() === code.toLowerCase())?.name ?? code;
  }

  protected async load(): Promise<void> {
    try {
      this.rows.set(await firstValueFrom(this.http.get<RequirementPdfRow[]>(API)));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }

  protected choose(event: Event): void {
    this.file = (event.target as HTMLInputElement).files?.[0] ?? null;
  }

  protected reset(): void {
    this.editingId.set(null);
    this.title = '';
    this.levels = [];
    this.sectors = [];
    this.file = null;
    const box = this.fileInput()?.nativeElement;
    if (box) box.value = '';
  }

  protected edit(p: RequirementPdfRow): void {
    this.editingId.set(p.id);
    this.title = p.title;
    this.levels = [...p.levels];
    this.sectors = [...p.nicSectors];
    this.success.set('');
    this.error.set('');
  }

  protected async save(): Promise<void> {
    this.error.set('');
    this.success.set('');
    const id = this.editingId();
    if (!this.title.trim()) return this.error.set(t('staff.requirementPdfs.title.required', 'Please give the PDF a title.'));
    if (!this.levels.length) return this.error.set(t('staff.requirementPdfs.levels.required', 'Please choose at least one certification level.'));
    if (!id && !this.file) return this.error.set(t('staff.requirementPdfs.file.required', 'Please choose the PDF file.'));
    this.busy.set(true);
    try {
      let r: MessageResponse;
      if (id) {
        r = await firstValueFrom(this.http.put<MessageResponse>(`${API}/${id}`, { title: this.title.trim(), levels: this.levels, nicSectors: this.sectors }));
      } else {
        const form = new FormData();
        form.append('file', this.file!);
        form.append('title', this.title.trim());
        this.levels.forEach((l) => form.append('levels', l));
        this.sectors.forEach((s) => form.append('nicSectors', s));
        r = await firstValueFrom(this.http.post<MessageResponse>(API, form));
      }
      this.success.set(r.message);
      this.reset();
      await this.load();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected async remove(p: RequirementPdfRow): Promise<void> {
    if (!(await this.confirms.ask({
      title: t('staff.requirementPdfs.remove.title', 'Remove this PDF?'),
      message: t('staff.requirementPdfs.remove.message', '"{name}" is no longer opened by the app. Its units get the next matching PDF, or the designed one.', { name: p.title }),
      confirmLabel: t('staff.requirementPdfs.remove.button', 'Remove'), danger: true,
    }))) return;
    this.busy.set(true);
    this.error.set('');
    try {
      this.success.set((await firstValueFrom(this.http.delete<MessageResponse>(`${API}/${p.id}`))).message);
      if (this.editingId() === p.id) this.reset();
      await this.load();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected view(p: RequirementPdfRow): Promise<void> {
    return this.open(`${API}/${p.id}/file`, null);
  }

  protected downloadDesigned(): Promise<void> {
    const sector = this.designedSector ? `?sector=${encodeURIComponent(this.designedSector)}` : '';
    const name = `certification-requirements-${this.level().toLowerCase()}${this.designedSector ? '-nic-' + this.designedSector : ''}.pdf`;
    return this.open(`/api/staff/questionnaire/${encodeURIComponent(this.level())}/all-requirements/pdf${sector}`, name);
  }

  /** Opens the PDF in a new tab, or downloads it with the given name. */
  private async open(url: string, downloadName: string | null): Promise<void> {
    this.error.set('');
    this.busy.set(true);
    try {
      const blob = await firstValueFrom(this.http.get(url, { responseType: 'blob' }));
      const href = URL.createObjectURL(new Blob([blob], { type: 'application/pdf' }));
      const a = document.createElement('a');
      a.href = href;
      if (downloadName) a.download = downloadName;
      else a.target = '_blank';
      a.rel = 'noopener';
      a.click();
      setTimeout(() => URL.revokeObjectURL(href), 60_000);
    } catch (err) {
      this.error.set(await blobErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
