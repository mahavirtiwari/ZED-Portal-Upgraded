import { DatePipe } from '@angular/common';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, OnDestroy, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { SideDrawer } from '../side-drawer';
import { ToastService } from '../toast';
import { AssessmentFlow, assessmentFlows } from './certification-levels';

/** Where a flow's design in force comes from (CertificationLevelsController.Designs). */
export type DesignSource = 'flow' | 'level' | 'builtin' | 'none';

export interface DesignItem {
  flow: AssessmentFlow;
  source: DesignSource;
  /** The text layout: the desktop certificate's, the site certificate's, or (2026-12-18) the new ZED design's (Bronze to ZED-X). */
  layout: 'desktop' | 'site' | 'zed';
  /** The pixel size a design of this flow must have. */
  width: number;
  height: number;
  uploadedOn: string | null;
  /** The level's flow today (new applications take it). */
  current: boolean;
  /** 2026-12-18: an old design uploaded for the flow that is not used (not in the new design's size). */
  ignoredUploadOn?: string | null;
}

export interface DesignsResponse {
  code: string;
  name: string;
  maxBytes: number;
  flows: DesignItem[];
}

/** A picture shown in the panel: the design in force, or a sample certificate. */
interface Shown {
  flow: AssessmentFlow;
  kind: 'design' | 'preview';
  url: string;
  /** The preview of a picture chosen but not saved yet. */
  pending: boolean;
}

const API = '/api/staff/settings/levels';
const MAX_BYTES = 2 * 1024 * 1024;

/**
 * 2026-12-02 (the user: "Please also keep provision to upload the design in admin login for all flow type"): Administration →
 * Certification Levels → a level's "Certificate designs", in the History-style right side panel. One certificate design per
 * assessment flow, for every level: the design in force (thumbnail; uploaded for the flow, the level's own, or built-in), Upload
 * (JPG / PNG up to 2 MB of the required pixel size), View, Download, "Use built-in" (removes the upload) and "Preview certificate"
 * (a sample certificate on the design, also on a picture chosen before it is saved). Wording: Administration → Texts.
 */
@Component({
  selector: 'zed-certificate-designs',
  imports: [DatePipe, SideDrawer, TextPipe],
  host: { '(document:keydown.escape)': 'escape()' },
  template: `
    <zed-side-drawer id="cert-designs" [title]="'Certificate designs' | t: 'staff.levels.designs.title'" [subtitle]="subtitle()" (closed)="closed.emit()">
      @if (shown(); as s) {
        <div class="cdz-view" data-designs-view>
          <button type="button" class="btn btn-link btn-sm p-0" (click)="back()">{{ '← Back to the designs' | t: 'staff.levels.designs.back' }}</button>
          <h4>{{ flowName(s.flow) }} · {{ s.kind === 'preview' ? ('Sample certificate' | t: 'staff.levels.designs.preview.title') : ('Design' | t: 'staff.levels.designs.view.title') }}</h4>
          @if (s.kind === 'preview') {
            <p class="cdz-note">{{ 'Sample texts and QR code drawn on the design, where a real certificate prints them. Check that nothing overlaps the artwork.' | t: 'staff.levels.designs.preview.note' }}</p>
          }
          <img class="cdz-big" [src]="s.url" [alt]="s.kind === 'preview' ? ('Sample certificate on the {flow} design' | t: 'staff.levels.designs.preview.alt' : { flow: flowName(s.flow) })
            : ('{flow} certificate design' | t: 'staff.levels.designs.view.alt' : { flow: flowName(s.flow) })" data-designs-image />
          <div class="cdz-btns">
            @if (s.pending) {
              <button type="button" class="btn btn-primary btn-sm" [disabled]="busy()" (click)="save(s.flow)" data-designs-save>{{ 'Save design' | t: 'staff.levels.designs.save' }}</button>
              <button type="button" class="btn btn-outline-primary btn-sm" [disabled]="busy()" (click)="discard(s.flow); back()">{{ 'Discard' | t: 'staff.levels.designs.discard' }}</button>
            }
            <a class="btn btn-outline-primary btn-sm" [href]="s.url" target="_blank" rel="noopener">{{ 'Open full size' | t: 'staff.levels.designs.fullSize' }}</a>
          </div>
        </div>
      } @else if (failed()) {
        <p class="cdz-error" role="alert">{{ failed() }}</p>
      } @else if (!data()) {
        <p class="cdz-note" role="status">{{ 'Loading…' | t: 'staff.levels.designs.loading' }}</p>
      } @else {
        <p class="cdz-note">{{ 'A certified unit gets the design of its level and its own assessment flow. Without one, the built-in design is used.' | t: 'staff.levels.designs.intro' }}</p>
        <ul class="cdz-list">
          @for (d of data()!.flows; track d.flow) {
            <li [class.cdz-on]="d.current" [attr.data-design-flow]="d.flow">
              <div class="cdz-thumb">
                @if (thumbs()[d.flow]; as src) { <img [src]="src" [alt]="'{flow} certificate design' | t: 'staff.levels.designs.view.alt' : { flow: flowName(d.flow) }" /> }
                @else { <span>{{ 'No design' | t: 'staff.levels.designs.noThumb' }}</span> }
              </div>
              <div class="cdz-main">
                <div class="cdz-head">
                  <strong>{{ flowName(d.flow) }}</strong>
                  @if (d.current) { <span class="cdz-tag">{{ 'Level’s flow now' | t: 'staff.levels.designs.current' }}</span> }
                </div>
                <span class="cdz-src" [class.cdz-up]="d.source === 'flow'" data-design-source>{{ sourceText(d) }}
                  @if (d.source === 'flow' && d.uploadedOn) { · {{ d.uploadedOn | date: 'd MMM y, h:mm a' }} }</span>
                <span class="cdz-meta">{{ d.layout === 'zed' ? ('New ZED certificate design (two QR codes)' | t: 'staff.levels.designs.layout.zed') : d.layout === 'desktop' ? ('Desktop certificate layout' | t: 'staff.levels.designs.layout.desktop') : ('Site certificate layout' | t: 'staff.levels.designs.layout.site') }}
                  · {{ 'Required size {width} × {height} px, JPG or PNG up to 2 MB' | t: 'staff.levels.designs.size' : { width: d.width, height: d.height } }}</span>
                @if (d.ignoredUploadOn) {
                  <p class="cdz-old" data-design-ignored>{{ 'An old design uploaded on {date} is not used: it is not in the new design’s size. Use built-in removes it.' | t: 'staff.levels.designs.ignored' : { date: (d.ignoredUploadOn | date: 'd MMM y') ?? '' } }}</p>
                }
                @if (pending()[d.flow]; as p) {
                  <div class="cdz-pending" data-design-pending>
                    <span>{{ 'Chosen: {file} ({size} KB). Not saved yet.' | t: 'staff.levels.designs.chosen' : { file: p.name, size: kb(p.size) } }}</span>
                    <div class="cdz-btns">
                      <button type="button" class="btn btn-outline-primary btn-sm" [disabled]="busy()" (click)="preview(d.flow)">{{ 'Preview certificate' | t: 'staff.levels.designs.previewButton' }}</button>
                      <button type="button" class="btn btn-primary btn-sm" [disabled]="busy()" (click)="save(d.flow)" data-designs-save>{{ 'Save design' | t: 'staff.levels.designs.save' }}</button>
                      <button type="button" class="btn btn-link btn-sm" [disabled]="busy()" (click)="discard(d.flow)">{{ 'Discard' | t: 'staff.levels.designs.discard' }}</button>
                    </div>
                  </div>
                } @else if (removing() === d.flow) {
                  <div class="cdz-pending" data-design-confirm>
                    <span>{{ 'Remove the uploaded design of {flow}? The built-in design applies again.' | t: 'staff.levels.designs.remove.confirm' : { flow: flowName(d.flow) } }}</span>
                    <div class="cdz-btns">
                      <button type="button" class="btn btn-danger btn-sm" [disabled]="busy()" (click)="remove(d.flow)" data-designs-remove-yes>{{ 'Use built-in' | t: 'staff.levels.designs.remove.button' }}</button>
                      <button type="button" class="btn btn-link btn-sm" [disabled]="busy()" (click)="removing.set(null)">{{ 'Keep it' | t: 'staff.levels.designs.remove.keep' }}</button>
                    </div>
                  </div>
                } @else {
                  <div class="cdz-btns">
                    <label class="btn btn-primary btn-sm" [class.disabled]="busy()">
                      {{ d.source === 'flow' ? ('Replace' | t: 'staff.levels.designs.replace') : ('Upload' | t: 'staff.levels.designs.upload') }}
                      <input type="file" class="visually-hidden" accept="image/png,image/jpeg" [disabled]="busy()" [attr.data-design-file]="d.flow"
                             [attr.aria-label]="'Upload the {flow} certificate design' | t: 'staff.levels.designs.uploadAria' : { flow: flowName(d.flow) }" (change)="choose(d.flow, $event)" />
                    </label>
                    @if (d.source !== 'none') {
                      <button type="button" class="btn btn-outline-primary btn-sm" [disabled]="busy()" (click)="preview(d.flow)" data-designs-preview>{{ 'Preview certificate' | t: 'staff.levels.designs.previewButton' }}</button>
                      <button type="button" class="btn btn-outline-primary btn-sm" [disabled]="busy()" (click)="view(d.flow)">{{ 'View' | t: 'staff.levels.designs.viewButton' }}</button>
                      <button type="button" class="btn btn-outline-primary btn-sm" [disabled]="busy()" (click)="download(d)">{{ 'Download' | t: 'staff.levels.designs.download' }}</button>
                    }
                    @if (d.source === 'flow' || d.ignoredUploadOn) {
                      <button type="button" class="btn btn-outline-danger btn-sm" [disabled]="busy()" (click)="removing.set(d.flow)" data-designs-remove>{{ 'Use built-in' | t: 'staff.levels.designs.remove.button' }}</button>
                    }
                  </div>
                }
                @if (errors()[d.flow]; as e) { <p class="cdz-error" role="alert">{{ e }}</p> }
              </div>
            </li>
          }
        </ul>
      }
      <div drawer-foot class="cdz-foot">
        <span class="cdz-note">{{ 'Certificates issued before a change keep their design.' | t: 'staff.levels.designs.foot' }}</span>
        <button type="button" class="btn btn-outline-primary btn-sm" (click)="closed.emit()">{{ 'Close' | t: 'staff.levels.designs.close' }}</button>
      </div>
    </zed-side-drawer>
  `,
  styles: `
    .cdz-note { margin: 0 0 12px; font-size: 12.5px; color: #5f6f70; }
    .cdz-error { margin: 8px 0 0; font-size: 12.5px; color: #b42318; }
    .cdz-old { margin: 8px 0 0; padding: 6px 10px; font-size: 12.5px; color: #7a4b00; background: #fff6e5; border: 1px solid #f3d9a4; border-radius: 6px; }
    .cdz-list { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 10px; }
    .cdz-list li { display: flex; gap: 12px; padding: 12px; border: 1px solid #dde7e8; border-radius: 10px; }
    .cdz-list li.cdz-on { border-color: #45a5ad; background: #f4f9f9; }
    .cdz-thumb { flex: none; width: 72px; height: 102px; border: 1px solid #dde7e8; border-radius: 4px; background: #fff; display: grid; place-items: center; overflow: hidden; }
    .cdz-thumb img { width: 100%; height: 100%; object-fit: contain; }
    .cdz-thumb span { font-size: 11px; color: #6f8487; text-align: center; padding: 4px; }
    .cdz-main { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 4px; font-size: 12.5px; color: #3d5559; }
    .cdz-head { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; }
    .cdz-head strong { font-size: 14px; color: #17373b; }
    .cdz-tag { font-size: 11px; font-weight: 600; color: #23656b; background: #dff0f0; border-radius: 10px; padding: 1px 8px; }
    .cdz-src { font-weight: 600; color: #6f8487; }
    .cdz-src.cdz-up { color: #1f7a4d; }
    .cdz-meta { font-size: 12px; color: #6f8487; overflow-wrap: anywhere; }
    .cdz-btns { display: flex; flex-wrap: wrap; gap: 6px; margin-top: 4px; }
    .cdz-btns .btn { white-space: normal; }
    .cdz-pending { margin-top: 4px; padding: 8px 10px; border-radius: 8px; background: #fff8e6; border: 1px solid #f0d58a; overflow-wrap: anywhere; }
    .cdz-view h4 { margin: 10px 0 8px; font-size: 15px; font-weight: 700; color: #17373b; }
    .cdz-big { display: block; width: 100%; height: auto; border: 1px solid #dde7e8; border-radius: 4px; margin-bottom: 10px; }
    .cdz-foot { display: flex; flex: 1; align-items: center; justify-content: space-between; gap: 12px; }
    .cdz-foot .cdz-note { margin: 0; }
  `,
})
export class CertificateDesigns implements OnInit, OnDestroy {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(ToastService);

  /** The level's code and name. */
  readonly code = input.required<string>();
  readonly name = input('');
  readonly closed = output<void>();

  protected readonly data = signal<DesignsResponse | null>(null);
  protected readonly failed = signal('');
  protected readonly busy = signal(false);
  protected readonly thumbs = signal<Partial<Record<AssessmentFlow, string>>>({});
  protected readonly pending = signal<Partial<Record<AssessmentFlow, File>>>({});
  protected readonly errors = signal<Partial<Record<AssessmentFlow, string>>>({});
  protected readonly removing = signal<AssessmentFlow | null>(null);
  protected readonly shown = signal<Shown | null>(null);
  private readonly urls = new Set<string>();

  protected readonly subtitle = computed(() => this.data()?.name || this.name());

  async ngOnInit(): Promise<void> {
    await this.load();
  }

  ngOnDestroy(): void {
    for (const u of this.urls) URL.revokeObjectURL(u);
    this.urls.clear();
  }

  private base(flow?: string): string {
    return `${API}/${encodeURIComponent(this.code())}/designs` + (flow ? `/${encodeURIComponent(flow)}` : '');
  }

  protected flowName(flow: string): string {
    return assessmentFlows().find((f) => f.value === flow)?.label ?? flow;
  }

  protected sourceText(d: DesignItem): string {
    switch (d.source) {
      case 'flow': return t('staff.levels.designs.source.flow', 'Uploaded for this flow');
      case 'level': return t('staff.levels.designs.source.level', 'The level’s own design (built-in for this flow)');
      case 'builtin': return d.layout === 'zed'
        ? t('staff.levels.designs.source.builtinNew', 'Built-in: the new ZED certificate design')
        : t('staff.levels.designs.source.builtin', 'Built-in design');
      default: return t('staff.levels.designs.source.none', 'No design yet: please upload one');
    }
  }

  protected kb(bytes: number): number {
    return Math.max(1, Math.round(bytes / 1024));
  }

  private keep(blob: Blob): string {
    const url = URL.createObjectURL(blob);
    this.urls.add(url);
    return url;
  }

  private drop(url: string | undefined): void {
    if (url && this.urls.delete(url)) URL.revokeObjectURL(url);
  }

  private setError(flow: AssessmentFlow, message: string): void {
    this.errors.update((e) => ({ ...e, [flow]: message }));
  }

  private async load(): Promise<void> {
    try {
      const d = await firstValueFrom(this.http.get<DesignsResponse>(this.base()));
      this.data.set(d);
      this.failed.set('');
      for (const u of Object.values(this.thumbs())) this.drop(u);
      this.thumbs.set({});
      await Promise.all(d.flows.filter((f) => f.source !== 'none').map(async (f) => {
        try {
          const blob = await firstValueFrom(this.http.get(this.base(f.flow), { params: { thumb: 'true' }, responseType: 'blob' }));
          this.thumbs.update((all) => ({ ...all, [f.flow]: this.keep(blob) }));
        } catch {
          // The thumbnail is only a help: the row still shows the design's source.
        }
      }));
    } catch (err) {
      this.failed.set(apiErrorMessage(err) || t('staff.levels.designs.failed', 'The certificate designs could not be loaded. Please try again in a moment.'));
    }
  }

  /** A picture chosen for a flow: checked here for type and size; saved only with "Save design". */
  protected choose(flow: AssessmentFlow, event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    input.value = '';
    this.setError(flow, '');
    if (!file) return;
    if (!/^image\/(png|jpeg)$/.test(file.type) || file.size > (this.data()?.maxBytes ?? MAX_BYTES)) {
      this.setError(flow, t('staff.levels.designs.badFile', 'Please choose a JPG or PNG image of up to 2 MB.'));
      return;
    }
    this.pending.update((p) => ({ ...p, [flow]: file }));
  }

  protected discard(flow: AssessmentFlow): void {
    this.pending.update((p) => ({ ...p, [flow]: undefined }));
    this.setError(flow, '');
  }

  private form(file: File): FormData {
    const form = new FormData();
    form.append('file', file, file.name);
    return form;
  }

  protected async save(flow: AssessmentFlow): Promise<void> {
    const file = this.pending()[flow];
    if (!file) return;
    this.busy.set(true);
    this.setError(flow, '');
    try {
      const r = await firstValueFrom(this.http.post<MessageResponse>(this.base(flow), this.form(file)));
      this.discard(flow);
      this.back();
      this.toast.success(r.message || t('staff.levels.designs.saved', 'Certificate design saved.'));
      await this.load();
    } catch (err) {
      this.back();
      this.setError(flow, apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected async remove(flow: AssessmentFlow): Promise<void> {
    this.busy.set(true);
    this.setError(flow, '');
    try {
      const r = await firstValueFrom(this.http.delete<MessageResponse>(this.base(flow)));
      this.removing.set(null);
      this.toast.success(r.message || t('staff.levels.designs.removed', 'The built-in design applies again.'));
      await this.load();
    } catch (err) {
      this.setError(flow, apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  /** A sample certificate on the chosen picture (not saved yet) or on the design in force. */
  protected async preview(flow: AssessmentFlow): Promise<void> {
    const file = this.pending()[flow];
    this.busy.set(true);
    this.setError(flow, '');
    try {
      const blob = file
        ? await firstValueFrom(this.http.post(`${this.base(flow)}/preview`, this.form(file), { responseType: 'blob' }))
        : await firstValueFrom(this.http.get(`${this.base(flow)}/preview`, { responseType: 'blob' }));
      this.show({ flow, kind: 'preview', url: this.keep(blob), pending: !!file });
    } catch (err) {
      this.setError(flow, await blobError(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected async view(flow: AssessmentFlow): Promise<void> {
    this.busy.set(true);
    this.setError(flow, '');
    try {
      const blob = await firstValueFrom(this.http.get(this.base(flow), { responseType: 'blob' }));
      this.show({ flow, kind: 'design', url: this.keep(blob), pending: false });
    } catch (err) {
      this.setError(flow, await blobError(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected async download(d: DesignItem): Promise<void> {
    this.busy.set(true);
    this.setError(d.flow, '');
    try {
      const blob = await firstValueFrom(this.http.get(this.base(d.flow), { params: { download: 'true' }, responseType: 'blob' }));
      const url = this.keep(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = `${this.code()}_${d.flow}_${d.source === 'flow' ? 'certificate' : 'built-in'}.${blob.type === 'image/png' ? 'png' : 'jpg'}`;
      a.click();
      setTimeout(() => this.drop(url), 30_000);
    } catch (err) {
      this.setError(d.flow, await blobError(err));
    } finally {
      this.busy.set(false);
    }
  }

  private show(s: Shown): void {
    this.drop(this.shown()?.url);
    this.shown.set(s);
  }

  /** Esc: back from a picture, else cancel the removal, else close the panel. */
  protected escape(): void {
    if (this.shown()) this.back();
    else if (this.removing()) this.removing.set(null);
    else this.closed.emit();
  }

  protected back(): void {
    this.drop(this.shown()?.url);
    this.shown.set(null);
  }
}

/** The server's message of a failed blob request (its problem JSON arrives as a Blob). */
async function blobError(err: unknown): Promise<string> {
  if (err instanceof HttpErrorResponse && err.error instanceof Blob) {
    try {
      const body = JSON.parse(await err.error.text()) as { title?: string; detail?: string };
      if (body.title || body.detail) return body.title || body.detail || '';
    } catch {
      // Not JSON: the generic message below.
    }
  }
  return apiErrorMessage(err);
}
