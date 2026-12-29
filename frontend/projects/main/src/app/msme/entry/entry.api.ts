import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { isV4Level } from '../shared/levels';

/**
 * Levels whose basic information and documents are shown on the web entry page (MsmeEntry.Levels on the server): ZED-X and
 * every level the Admin adds (any V4 level); Bronze, Silver and Gold on the assessment pages. 2026-11-14: read-only, as no
 * level has web entry (everything is entered in the ZED MSME app; Msme:WebEntry on the server). Not a surveillance or
 * milestone type.
 */
export const isWebEntryLevel = (level: string | null | undefined): boolean =>
  isV4Level(level) && !/(Surveillance|Milestone\d)$/i.test(level ?? '');

/** A field of the Admin's form (Admin → App Forms), as the app gets it (AppForms.ToAppJson). */
export interface FormField {
  key: string;
  label: string;
  type: string;
  required: boolean;
  custom: boolean;
  section: string;
  order: number;
  help?: string;
  heading?: string;
  options?: string[];
  optionsSource?: string;
  separator?: string;
  maxItems?: number;
  maxLength?: number;
  min?: number;
  max?: number;
  when?: { field: string; equals: string };
  columns?: FormField[];
}

export interface FormDefinition {
  form: string;
  name: string;
  version: string;
  sections: { key: string; label: string }[];
  fields: FormField[];
}

export interface EntryFile {
  id: string;
  url: string;
  isPdf: boolean;
}

/**
 * An NC on an App Forms answer (answered in the ZED MSME app; read-only here). 2026-12-21: `type`, and for a photo field its
 * new photos (once answered) and the ones found not valid.
 */
export interface EntryNcFormField {
  key: string;
  label: string;
  assessorRemarks: string | null;
  previousValue: string | null;
  value: string | null;
  answered: boolean;
  type?: string | null;
  photos?: EntryFile[] | null;
  previousPhotos?: EntryFile[] | null;
}

export interface EntryProduct {
  productName: string | null;
  exported: string | null;
  productPhoto: EntryFile | null;
  productDescriptionPhoto: EntryFile | null;
  /** 2026-12-29: the product's customers, capacity and utilisation by column key, on a form that asks them of each product. */
  details?: Record<string, string> | null;
}

export interface EntryRawMaterial {
  rawMaterialName: string | null;
  rawMaterialPercentage: string | null;
  countryName: string | null;
}

export interface EntryEvidence {
  id: number;
  code: string;
  name: string;
  help: string | null;
  /** Needed for the final submit. */
  required: boolean;
  uploaded: boolean;
  url: string | null;
}

export interface EntrySection {
  code: string;
  /** 2026-12-03 (migration 0126): the number the parameter is shown as; null = its code. */
  shownAs?: string | null;
  name: string;
  /** videoUrl: the Admin's video for the requirement (2026-11-08). */
  requirements: { code: string; name: string; evidences: EntryEvidence[]; videoUrl?: string | null }[];
}

export interface EntryState {
  certification: string;
  paid: boolean;
  /** Paid and not yet final-submitted. */
  editable: boolean;
  submitted: boolean;
  certificationStatus: number | null;
  basicInfoSaved: boolean;
  form: FormDefinition;
  saved: {
    answers: Record<string, string | string[] | null>;
    products: EntryProduct[];
    rawMaterials: EntryRawMaterial[];
    siteExteriorPhotos: EntryFile[];
    /** The Admin's own fields; several choices as a JSON array text; repeating entries as a JSON list of entries. */
    custom: Record<string, string | null>;
    /** 2026-11-16: the photos of the Admin's repeating entries, by photo id. */
    customPhotos?: Record<string, EntryFile>;
  };
  sections: EntrySection[];
  /** The open non-conformance (null when none is open). */
  nc?: EntryNc | null;
  /** 2026-11-14: false or absent: read-only, everything is entered in the ZED MSME app (Msme:WebEntry on the server). */
  webEntry?: boolean;
}

export interface EntryNc {
  number: number;
  /** Present when the assessor raised the NC on the site exterior photos. */
  siteExterior: { assessorRemarks: string | null; previousPhotos: string[]; answered: boolean } | null;
  products: { id: number; productName: string | null; assessorRemarks: string | null; answered: boolean }[];
  sections: {
    code: string;
    name: string;
    requirements: { id: number; code: string; name: string; assessorRemarks: string | null; answered: boolean; url: string | null }[];
  }[];
  /** NCs on the Admin's "Validation required" Basic Information fields (answered in the ZED MSME app only). */
  formFields?: EntryNcFormField[] | null;
}

export interface EntryMessage {
  message: string;
}

/** Client for api/msme/entry (Zed.Portal MsmeEntryController). */
@Injectable({ providedIn: 'root' })
export class EntryApi {
  private readonly http = inject(HttpClient);

  private url(level: string, path = ''): string {
    return `/api/msme/entry/${encodeURIComponent(level)}${path}`;
  }

  state(level: string): Observable<EntryState> {
    return this.http.get<EntryState>(this.url(level));
  }

  /** `body`: the `data` part (JSON) and the new photos under their upload names. */
  saveBasicInfo(level: string, body: FormData): Observable<EntryMessage> {
    return this.http.post<EntryMessage>(this.url(level, '/basic-info'), body);
  }

  uploadEvidence(level: string, evidenceId: number, files: File[]): Observable<EntryMessage> {
    const body = new FormData();
    for (const f of files) body.append('files', f, f.name);
    return this.http.post<EntryMessage>(this.url(level, `/evidences/${evidenceId}`), body);
  }

  ncRequirement(level: string, requirementId: number, files: File[], remarks: string): Observable<EntryMessage> {
    const body = new FormData();
    for (const f of files) body.append('files', f, f.name);
    body.append('remarks', remarks);
    return this.http.post<EntryMessage>(this.url(level, `/nc/requirements/${requirementId}`), body);
  }

  ncProduct(level: string, productId: number, productPhoto: File, descriptionPhoto: File, remarks: string): Observable<EntryMessage> {
    const body = new FormData();
    body.append('productPhoto', productPhoto, productPhoto.name);
    body.append('descriptionPhoto', descriptionPhoto, descriptionPhoto.name);
    body.append('remarks', remarks);
    return this.http.post<EntryMessage>(this.url(level, `/nc/products/${productId}`), body);
  }

  ncSiteExterior(level: string, files: File[], remarks: string, position: { latitude: string; longitude: string } | null): Observable<EntryMessage> {
    const body = new FormData();
    for (const f of files) body.append('files', f, f.name);
    body.append('remarks', remarks);
    if (position) {
      body.append('latitude', position.latitude);
      body.append('longitude', position.longitude);
    }
    return this.http.post<EntryMessage>(this.url(level, '/nc/site-exterior'), body);
  }

  finalSubmit(level: string): Observable<EntryMessage> {
    return this.http.post<EntryMessage>(this.url(level, '/final-submit'), {});
  }
}
