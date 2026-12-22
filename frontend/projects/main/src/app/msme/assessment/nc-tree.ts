import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, input, output, signal } from '@angular/core';
import { TextPipe } from '../../content/page-text';
import { NcHelpTemplate } from './assessment.api';
import { FileItem } from './assessment-view';
import { NcVideoDialog } from './nc-help';
import { NcTreeRequirement, nodeReplied } from './nc-nodes';

/** The file type's colour: PDF red, Word blue, Excel green, else teal. */
export function fileTypeClass(t: NcHelpTemplate): string {
  const f = (t.fileType || '').toLowerCase();
  return f === 'pdf' ? 'ft-pdf' : f === 'doc' || f === 'docx' ? 'ft-doc' : f === 'xls' || f === 'xlsx' || f === 'csv' ? 'ft-xls' : 'ft-other';
}

/**
 * 2026-12-22 (the user's approved design msme-web-nc-design.html): one requirement of an NC round on the applicant's web page, as the
 * ZED MSME app's NC screen: a number badge, the title and purpose, the requirement's video (red), and only the raised checkpoints as a
 * tree under it. Each checkpoint: "Checkpoint N" and its text, its Conformance, the assessor's remark once, how to close it, its own
 * templates (blue Download), and the unit's reply (camera photos, comment, date) or where to reply in the app. Read-only.
 */
@Component({
  selector: 'zed-msme-nc-requirement',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [TextPipe, DatePipe, NgTemplateOutlet, NcVideoDialog],
  templateUrl: './nc-requirement.html',
  styleUrl: './nc-tree.scss',
})
export class NcRequirementCard {
  readonly req = input.required<NcTreeRequirement>();
  /** The download address of a template (AssessmentApi.ncSampleUrl). */
  readonly sampleUrl = input.required<(t: NcHelpTemplate) => string>();
  /** A reply photo to open larger (the page's preview). */
  readonly view = output<string>();

  protected readonly playing = signal(false);
  protected readonly replied = nodeReplied;
  protected readonly fileType = fileTypeClass;

  protected tag(t: NcHelpTemplate): string {
    return (t.fileType || 'file').toUpperCase();
  }
}

/** The photos of a Site Exterior / Product NC (photos the assessor reviewed, or the unit's reply). */
export interface NcPhotoItemReply {
  text: string;
  date: unknown;
  photos: FileItem[];
}

/**
 * 2026-12-22: a Site Exterior / Product photo NC in the same card look as the checkpoints: the assessor's remark, the photos the
 * assessor reviewed, then the unit's reply (photos and comment) or where to reply in the app. Read-only.
 */
@Component({
  selector: 'zed-msme-nc-photo-item',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [TextPipe, NgTemplateOutlet],
  templateUrl: './nc-photo-item.html',
  styleUrl: './nc-tree.scss',
})
export class NcPhotoItemCard {
  readonly title = input.required<string>();
  readonly item = input.required<string>();
  readonly remark = input<unknown>(null);
  readonly reviewed = input<readonly FileItem[]>([]);
  /** Null while the unit has not replied. */
  readonly reply = input<NcPhotoItemReply | null>(null);
  readonly view = output<FileItem>();

  protected text(v: unknown): string {
    return v === null || v === undefined ? '' : String(v).trim();
  }
}
