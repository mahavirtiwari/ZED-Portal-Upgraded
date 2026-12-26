import { Component, computed, input, output } from '@angular/core';
import { TextPipe } from '../../../content/page-text';
import { distanceM, distanceText } from '../../case-overview/case-overview';
import { photoCoordinates } from '../../photo-caption';
import { DatesPipe } from '../../date-text';
import type { MilestoneOwnerVideo } from './milestones.api';

/**
 * 2026-12-14 (the user, approved design): the Owner video bytes tab of the handholding milestone page. Once milestone 3's owner
 * video byte is in: the video large with a normal player, the owner (photograph, name, designation) beside it and when, how
 * long and where it was recorded as tiles. Before that: what will come, when, and where the unit is on the milestones.
 */
@Component({
  selector: 'zed-milestone-owner-video',
  imports: [TextPipe, DatesPipe],
  template: `
    @if (video(); as ov) {
      <section class="mov" data-owner-video>
        <div class="mov-head">
          <h4>{{ 'Owner video byte' | t: 'staff.milestoneOwnerVideo.title' }}</h4>
          <span class="mov-chip info">{{ 'Milestone {n}' | t: 'staff.milestoneOwnerVideo.milestone' : { n: 3 } }}</span>
          @if (ov.videoUrl) { <span class="mov-chip ok">{{ 'Recorded' | t: 'staff.milestoneOwnerVideo.recorded' }}</span> }
        </div>
        <div class="mov-g">
          <div>
            @if (ov.videoUrl) {
              <video class="mov-video" controls preload="metadata" playsinline [src]="ov.videoUrl"></video>
            } @else {
              <div class="mov-video mov-novid">{{ 'The video has not arrived yet.' | t: 'staff.milestoneOwnerVideo.noVideo' }}</div>
            }
          </div>
          <div>
            <div class="mov-owner">
              <span class="mov-av">
                @if (ov.photoUrl) {
                  <button type="button" (click)="openImage.emit(ov.photoUrl!)" [attr.aria-label]="'Owner photograph' | t: 'staff.milestoneOwnerVideo.photo'"><img [src]="ov.photoUrl" [alt]="'Owner photograph' | t: 'staff.milestoneOwnerVideo.photo'" /></button>
                }
              </span>
              <span class="mov-who">
                <span class="mov-k">{{ 'Owner' | t: 'staff.milestoneOwnerVideo.owner' }}</span>
                <b data-owner-name>{{ ov.name || '—' }}</b>
                <!-- 2026-12-17 (handholding test): the button sat over the designation; each on its own line now. -->
                <span class="mov-des" data-owner-designation>{{ ov.designation || '—' }}</span>
                @if (ov.photoUrl) {
                  <span class="mov-act"><button type="button" class="btn mov-btn" (click)="openImage.emit(ov.photoUrl!)">{{ 'View photograph' | t: 'staff.milestoneOwnerVideo.viewPhoto' }}</button></span>
                } @else {
                  <small class="mov-dim">{{ 'No photograph' | t: 'staff.milestoneOwnerVideo.noPhoto' }}</small>
                }
              </span>
            </div>
            <div class="mov-facts">
              <div><span class="mov-k">{{ 'Recorded on' | t: 'staff.milestoneOwnerVideo.recordedOn' }}</span><b>{{ (ov.recordedAt | dates) || '—' }}</b></div>
              <div><span class="mov-k">{{ 'Length' | t: 'staff.milestoneOwnerVideo.length' }}</span><b data-owner-length>{{ length() || '—' }}</b></div>
              <div class="mov-wide">
                <span class="mov-k">{{ 'Where recorded' | t: 'staff.milestoneOwnerVideo.where' }}</span>
                @if (coords(); as c) {
                  <b>{{ c }}</b>
                  <small>@if (away(); as a) { {{ '{distance} from the unit' | t: 'staff.milestoneOwnerVideo.fromUnit' : { distance: a } }} · }<a [href]="mapHref()" target="_blank" rel="noopener">{{ 'View on map' | t: 'staff.milestoneOwnerVideo.map' }}</a></small>
                } @else {
                  <b>{{ 'Location not recorded' | t: 'staff.milestoneOwnerVideo.noLocation' }}</b>
                }
              </div>
            </div>
          </div>
        </div>
      </section>
    } @else {
      <section class="mov-empty" data-owner-video-empty>
        <span class="mov-ic" aria-hidden="true"><svg viewBox="0 0 24 24"><rect x="2.5" y="6" width="13" height="12" rx="2" /><path d="M15.5 10.5l6-3v9l-6-3" /></svg></span>
        <div>
          <h4>{{ 'The owner video byte is recorded at milestone 3' | t: 'staff.milestoneOwnerVideo.emptyTitle' }}</h4>
          <p class="ms-empty">{{ 'No owner video yet.' | t: 'staff.milestoneDetails.ownerVideo.empty' }}
            {{ 'The lead consultant records a short video of the owner of the unit in the ZED Consultant app during the milestone 3 visit, before the closing meeting.' | t: 'staff.milestoneOwnerVideo.emptyText' }}</p>
          <div class="mov-steps">
            @for (n of [1, 2, 3]; track n) {
              @if (n > 1) { <span class="mov-arrow" aria-hidden="true">→</span> }
              <span class="mov-st" [class.now]="n === milestone()" [class.done]="n < milestone()" [class.v]="n === 3 && milestone() !== 3" [attr.data-owner-step]="n">
                @if (n < milestone()) { ✓ }
                {{ 'Milestone {n}' | t: 'staff.milestoneOwnerVideo.milestone' : { n } }}@if (n === milestone()) { · {{ 'in progress' | t: 'staff.milestoneOwnerVideo.inProgress' }} }@if (n === 3) { · {{ 'owner video' | t: 'staff.milestoneOwnerVideo.ownerVideoStep' }} }
              </span>
            }
          </div>
          <div class="mov-will">
            <span>{{ 'Will show: the video' | t: 'staff.milestoneOwnerVideo.willVideo' }}</span>
            <span>{{ 'the owner photograph, name and designation' | t: 'staff.milestoneOwnerVideo.willOwner' }}</span>
            <span>{{ 'when and where it was recorded' | t: 'staff.milestoneOwnerVideo.willWhen' }}</span>
          </div>
        </div>
      </section>
    }
  `,
  styles: `
    :host { display: block; }
    .mov, .mov-empty { background: #fff; border: 1px solid #dbe6e7; border-radius: 16px; padding: 22px; }
    .mov-head { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; margin: 0 0 18px; }
    .mov-head h4, .mov-empty h4 { margin: 0; font-size: 18px; font-weight: 700; color: var(--zt-ink); }
    .mov-chip { display: inline-flex; font-size: 12px; font-weight: 600; border-radius: 999px; padding: 3px 10px; }
    .mov-chip.ok { background: #e2f4e7; color: #1e6b34; }
    .mov-chip.info { background: var(--zt-tint); color: var(--zt-dark); }
    .mov-k { display: block; font-size: 11px; font-weight: 700; letter-spacing: 0.5px; text-transform: uppercase; color: #5c7072; }
    .mov-g { display: grid; grid-template-columns: minmax(0, 1.6fr) minmax(0, 1fr); gap: 22px; align-items: start; }
    .mov-video { display: block; width: 100%; aspect-ratio: 16 / 9; border-radius: 14px; background: var(--zt-ink); }
    .mov-novid { display: grid; place-items: center; color: #dbe6e7; font-size: 13px; }
    .mov-owner { display: grid; grid-template-columns: 84px minmax(0, 1fr); gap: 14px; align-items: center; border: 1px solid #e2eaeb; border-radius: 14px; padding: 16px; margin: 0 0 14px; }
    .mov-av { width: 84px; height: 84px; border-radius: 50%; overflow: hidden; background: #cfdcdd; border: 3px solid var(--zt-tint); }
    .mov-av button { display: block; width: 100%; height: 100%; padding: 0; border: 0; background: none; }
    .mov-av img { width: 100%; height: 100%; object-fit: cover; display: block; }
    .mov-who { min-width: 0; overflow-wrap: anywhere; color: #5c7072; font-size: 13.5px; }
    .mov-who b { display: block; font-size: 17px; color: var(--zt-ink); }
    .mov-des, .mov-act { display: block; }
    .mov-act { margin-top: 8px; }
    .mov-btn { position: static; float: none; margin: 0; background: var(--zt-ink); border-color: var(--zt-ink); color: #fff; font-size: 12px; font-weight: 600; padding: 3px 12px; }
    .mov-btn:hover, .mov-btn:focus { background: var(--zt-ink); color: #fff; }
    .mov-dim { display: block; margin-top: 6px; }
    .mov-facts { display: grid; grid-template-columns: 1fr 1fr; gap: 10px; }
    .mov-facts div { background: #f5f9f9; border-radius: 12px; padding: 10px 12px; min-width: 0; overflow-wrap: anywhere; }
    .mov-facts b { display: block; margin-top: 3px; font-size: 14px; font-weight: 600; color: var(--zt-ink); }
    .mov-facts small { display: block; margin-top: 2px; font-size: 12px; color: #5c7072; }
    .mov-wide { grid-column: 1 / -1; }
    .mov-empty { display: grid; grid-template-columns: 110px minmax(0, 1fr); gap: 22px; align-items: center; border-style: dashed; border-color: #b5c6c7; }
    .mov-ic { width: 110px; height: 110px; border-radius: 24px; background: var(--zt-tint); display: grid; place-items: center; }
    .mov-ic svg { width: 52px; height: 52px; fill: none; stroke: var(--zt-dark); stroke-width: 1.6; stroke-linecap: round; stroke-linejoin: round; }
    .mov-empty .ms-empty { margin: 6px 0 14px; padding: 0; color: #5c7072; font-size: 13.5px; }
    .mov-steps { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
    .mov-st { font-size: 12.5px; font-weight: 600; border-radius: 999px; padding: 4px 12px; border: 1px solid #dbe6e7; color: #5c7072; background: #fff; }
    .mov-st.done { border-color: #bfe3c8; color: #1e6b34; background: #f1faf3; }
    .mov-st.now { border-color: var(--zt-dark); color: var(--zt-dark); background: var(--zt-tint-2); }
    .mov-st.v { border-color: #c9a64a; color: #7a5c0a; background: #fdf8ea; }
    .mov-arrow { color: #6f8487; }
    .mov-will { display: flex; flex-wrap: wrap; gap: 8px; margin-top: 16px; }
    .mov-will span { font-size: 12.5px; padding: 4px 10px; border-radius: 8px; background: #f5f9f9; color: #3d5559; }
    @media (max-width: 900px) { .mov-g, .mov-empty { grid-template-columns: minmax(0, 1fr); } }
  `,
})
export class MilestoneOwnerVideoTab {
  readonly video = input<MilestoneOwnerVideo | null | undefined>(null);
  /** The page's milestone (1-3), for the steps while nothing has been recorded. */
  readonly milestone = input(1);
  readonly unit = input<{ lat: number; lng: number } | null>(null);
  readonly openImage = output<string>();

  /** 86 → "1 min 26 s"; 58 → "58 s". */
  protected readonly length = computed(() => {
    const s = Math.round(this.video()?.durationSeconds ?? 0);
    if (s <= 0) return '';
    const m = Math.floor(s / 60);
    return m ? `${m} min ${s % 60} s` : `${s} s`;
  });

  protected readonly coords = computed(() => photoCoordinates(this.video()?.latitude, this.video()?.longitude));

  protected readonly away = computed(() => {
    const u = this.unit();
    const a = Number(this.video()?.latitude);
    const b = Number(this.video()?.longitude);
    return u && this.coords() && Number.isFinite(a) && Number.isFinite(b) ? distanceText(distanceM(u, { lat: a, lng: b })) : '';
  });

  protected readonly mapHref = computed(() => `https://www.google.com/maps?q=${Number(this.video()?.latitude)},${Number(this.video()?.longitude)}`);
}
