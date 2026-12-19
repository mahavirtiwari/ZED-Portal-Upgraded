import { ChangeDetectionStrategy, Component, computed, inject, input, output, signal } from '@angular/core';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { TextPipe } from '../../content/page-text';
import { NcHelpRequirement, NcHelpTemplate, NcHelpVideo } from './assessment.api';

const YOUTUBE_EMBED = /^https:\/\/www\.youtube-nocookie\.com\/embed\/[A-Za-z0-9_-]{11}$/;
const HTTPS = /^https:\/\/[^\s"'<>\\]+$/i;

/**
 * 2026-12-19 (security audit L-11): video players that may keep their own site's rights in the frame (cookies, storage), which
 * they need to play. Any other page is framed without them, and never a page of the portal's own address.
 */
const VIDEO_PLAYER_HOSTS = ['www.youtube-nocookie.com', 'player.vimeo.com', 'www.dailymotion.com', 'geo.dailymotion.com'];

function hostOf(src: string): string | null {
  try {
    return new URL(src).host.toLowerCase();
  } catch {
    return null;
  }
}

/** The video when it can be played inside the page (the server's kinds, checked again here); else null (no button). */
export function playableVideo(v: NcHelpVideo | null | undefined, ownHost: string = location.host): NcHelpVideo | null {
  if (!v || typeof v.src !== 'string') return null;
  if (v.kind === 'youtube') return YOUTUBE_EMBED.test(v.src) ? v : null;
  if (v.kind === 'page' && hostOf(v.src) === ownHost.toLowerCase()) return null;
  return (v.kind === 'file' || v.kind === 'page') && HTTPS.test(v.src) ? v : null;
}

/** Whether the frame may keep its site's rights: YouTube's privacy embed and the known video players only. */
export function trustedPlayer(v: NcHelpVideo): boolean {
  const host = hostOf(v.src);
  return v.kind === 'youtube' || (host !== null && VIDEO_PLAYER_HOSTS.includes(host));
}

/** The address the player frame opens: YouTube's privacy-enhanced embed without related videos, started at once. */
export function videoFrameSrc(v: NcHelpVideo): string {
  return v.kind === 'youtube' ? `${v.src}?rel=0&modestbranding=1&playsinline=1&autoplay=1` : v.src;
}

/**
 * 2026-12-04 (approved by the product owner): the requirement's video, played inside the page and never offered as a download:
 * YouTube through youtube-nocookie.com's embed, a video file in the browser's player without its download control, any other
 * https page in a frame that may not download, open windows or leave the page (sandbox).
 */
@Component({
  selector: 'zed-msme-nc-video',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [TextPipe],
  template: `
    <div class="modal d-block nch-video-modal" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="nchVideoTitle" (click)="closed.emit()" (keydown.escape)="closed.emit()">
      <div class="modal-dialog modal-lg modal-dialog-centered" (click)="$event.stopPropagation()">
        <div class="modal-content">
          <div class="modal-header nch-video-head">
            <h3 class="registration-title m-0" id="nchVideoTitle">{{ title() || ('Requirement video' | t: 'msme.assessment.ncHelp.videoTitle') }}</h3>
            <button type="button" class="btn btn-link p-0" [attr.aria-label]="'Close' | t: 'msme.assessment.closeAria'" (click)="closed.emit()"><img src="/Images/svgicons/close.svg" alt="" /></button>
          </div>
          <div class="modal-body p-0">
            <div class="nch-video-frame">
              @if (video().kind === 'file') {
                <video [src]="video().src" controls autoplay playsinline disablepictureinpicture controlslist="nodownload noremoteplayback" (contextmenu)="$event.preventDefault()"></video>
              } @else if (player()) {
                <iframe [src]="frame()" [title]="title() || ('Requirement video' | t: 'msme.assessment.ncHelp.videoTitle')"
                  sandbox="allow-scripts allow-same-origin allow-presentation" referrerpolicy="strict-origin-when-cross-origin"
                  allow="autoplay; encrypted-media; fullscreen; picture-in-picture" allowfullscreen></iframe>
              } @else {
                <iframe [src]="frame()" [title]="title() || ('Requirement video' | t: 'msme.assessment.ncHelp.videoTitle')"
                  sandbox="allow-scripts allow-presentation" referrerpolicy="strict-origin-when-cross-origin"
                  allow="autoplay; fullscreen" allowfullscreen></iframe>
              }
            </div>
          </div>
        </div>
      </div>
    </div>
    <div class="modal-backdrop show nch-video-backdrop"></div>
  `,
  styles: [
    `
      .nch-video-modal { z-index: 1070; }
      .nch-video-backdrop { z-index: 1065; }
      .nch-video-head { display: flex; align-items: center; justify-content: space-between; gap: 12px; }
      .nch-video-head h3 { font-size: 16px; overflow-wrap: anywhere; }
      .nch-video-frame { position: relative; width: 100%; aspect-ratio: 16 / 9; background: #000; }
      .nch-video-frame iframe, .nch-video-frame video { position: absolute; inset: 0; width: 100%; height: 100%; border: 0; }
    `,
  ],
})
export class NcVideoDialog {
  readonly video = input.required<NcHelpVideo>();
  readonly title = input<string | null>(null);
  readonly closed = output<void>();

  private readonly sanitizer = inject(DomSanitizer);
  /** A known video player (frame keeps its site's rights); any other page is framed as an opaque origin. */
  protected readonly player = computed(() => trustedPlayer(this.video()));
  /** Only addresses that passed {@link playableVideo} reach the frame. */
  protected readonly frame = computed<SafeResourceUrl | null>(() => {
    const v = playableVideo(this.video());
    return v ? this.sanitizer.bypassSecurityTrustResourceUrl(videoFrameSrc(v)) : null;
  });
}

/**
 * 2026-12-04 (approved by the product owner): the help on one requirement of the open NC, inside its card in the applicant's NC
 * section. Read-only (the unit closes the NC in the ZED MSME app): the requirement's purpose and video, then each checkpoint the
 * assessor answered No or Partial with the assessor's remark, what to do and the suggested templates (downloads). Only what the
 * Admin entered is shown.
 */
@Component({
  selector: 'zed-msme-nc-help',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [TextPipe, NcVideoDialog],
  templateUrl: './nc-help.html',
  styleUrl: './nc-help.scss',
})
export class NcHelpCard {
  readonly help = input.required<NcHelpRequirement>();
  /** The download address of a template (AssessmentApi.ncSampleUrl). */
  readonly sampleUrl = input.required<(t: NcHelpTemplate) => string>();

  protected readonly video = computed(() => playableVideo(this.help().video));
  protected readonly playing = signal(false);

  protected fileTag(t: NcHelpTemplate): string {
    return (t.fileType || 'file').toUpperCase();
  }
}
