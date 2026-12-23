import { Component, ViewEncapsulation, input } from '@angular/core';
import { withApiBase } from '../api-base';
import { TextPipe } from '../content/page-text';
import { CaseStudyOwner } from './case-study.api';
import { PhotoPair } from './case-study-layout';
import { CaseStudyFoot, CaseStudyHead, CaseStudySweep } from './case-study-parts';

/** "Before and after" (2026-12-23): the same area before the handholding and after it, side by side, three pairs a page. */
@Component({
  selector: 'zed-cs-photos',
  imports: [TextPipe, CaseStudyHead, CaseStudyFoot],
  template: `
    @for (pairs of pages(); track $index; let first = $first) {
      <section class="rp-sheet cs-sheet" [id]="first ? 'cs-photos' : 'cs-photos-' + ($index + 1)">
        <zed-cs-head [heading]="'Before and after' | t: 'common.caseStudy.photos.title'"
          [sub]="first ? ('The same areas of the unit, before and after the handholding' | t: 'common.caseStudy.photos.sub') : ('Continued' | t: 'common.caseStudy.continued')" />
        @for (p of pairs; track $index) {
          @let title = p.kind === 'evidence' ? ('Evidence of the work' | t: 'common.caseStudy.photos.evidence') : p.title;
          <article class="cs-pr">
            @if (p.first && title) { <h3>{{ title }}</h3> }
            <div class="cs-two">
              @if (p.before; as x) {
                <figure class="cs-ph">
                  <img [src]="api(x.url)" [alt]="'{area}, before the handholding' | t: 'common.caseStudy.photos.beforeAlt' : { area: title }" />
                  <span class="cs-tag cs-t0">{{ 'Before' | t: 'common.caseStudy.before' }}</span>
                  <figcaption><span>{{ x.taken }}</span>@if (x.latitude && x.longitude) { <span>{{ x.latitude }}, {{ x.longitude }}</span> }</figcaption>
                </figure>
              } @else if (p.noBefore) {
                <div class="cs-ph cs-none"><span class="cs-tag cs-t0">{{ 'Before' | t: 'common.caseStudy.before' }}</span><p>{{ 'No photo before the handholding' | t: 'common.caseStudy.photos.noBefore' }}</p></div>
              } @else { <div></div> }
              @if (p.after; as x) {
                <figure class="cs-ph">
                  <img [src]="api(x.url)" [alt]="'{area}, after the handholding' | t: 'common.caseStudy.photos.afterAlt' : { area: title }" />
                  <span class="cs-tag cs-t1">{{ 'After' | t: 'common.caseStudy.after' }}</span>
                  <figcaption><span>{{ x.taken }}</span>@if (x.latitude && x.longitude) { <span>{{ x.latitude }}, {{ x.longitude }}</span> }</figcaption>
                </figure>
              } @else if (p.noAfter) {
                <div class="cs-ph cs-none"><span class="cs-tag cs-t1">{{ 'After' | t: 'common.caseStudy.after' }}</span><p>{{ 'No photo after the handholding' | t: 'common.caseStudy.photos.noAfter' }}</p></div>
              }
            </div>
          </article>
        }
        <zed-cs-foot [unit]="unit()" [page]="page() + $index" />
      </section>
    }
  `,
  styleUrl: './case-study-photos.scss',
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class CaseStudyPhotos {
  readonly pages = input.required<PhotoPair[][]>();
  readonly unit = input.required<string>();
  readonly page = input.required<number>();
  protected readonly api = withApiBase;
}

/**
 * "Hear from the owner" (2026-12-23): the owner's photo large, their name, and the video: played on the page on a screen, a QR code
 * in print (and beside the video, to open it on a phone).
 */
@Component({
  selector: 'zed-cs-owner',
  imports: [TextPipe, CaseStudySweep, CaseStudyFoot],
  template: `
    @let o = owner();
    <section class="rp-sheet cs-sheet cs-owner" id="cs-owner">
      <div class="cs-ow">
        <div class="cs-ow-ph">
          @if (o.photo) { <img [src]="api(o.photo)" [alt]="o.name || ('Owner' | t: 'common.caseStudy.owner.photoAlt')" /> }
          @else { <zed-cs-sweep uid="cso" shape="M0 0H470V700H0Z" [width]="470" [height]="700" [rows]="7" /> }
        </div>
        <div class="cs-ow-tx">
          <img class="cs-hl" src="Images/report/zed-logo-large.png" alt="ZED" />
          <h2>{{ 'Hear from the owner' | t: 'common.caseStudy.owner.title' }}</h2>
          <div class="cs-who">
            @if (o.name) { <b>{{ o.name }}</b> }
            @if (o.designation) { <p>{{ o.designation }}</p> }
            <p class="cs-mut">{{ unit() }}</p>
          </div>
        </div>
      </div>
      @if (o.video) {
        <div class="cs-ow-vid">
          <video class="rp-screen" controls preload="metadata" playsinline [src]="api(o.video)">{{ 'Your browser cannot play this video.' | t: 'common.caseStudy.owner.noVideo' }}</video>
          @if (o.videoQr) { <img class="cs-qr" [src]="o.videoQr" [alt]="'QR code of the owner\\'s video' | t: 'common.caseStudy.owner.qrAlt'" /> }
          <div>
            <h3>{{ 'Scan to watch the video' | t: 'common.caseStudy.owner.scan' }}</h3>
            <p>{{ o.name ? ('{name}, in their own words, at the unit.' | t: 'common.caseStudy.owner.words' : { name: o.name }) : ('The owner, in their own words, at the unit.' | t: 'common.caseStudy.owner.wordsNoName') }}</p>
            @if (o.recordedAt) { <p class="cs-mut">{{ 'Recorded on {date}' | t: 'common.caseStudy.owner.recorded' : { date: o.recordedAt } }}</p> }
          </div>
        </div>
      }
      <zed-cs-foot [unit]="unit()" [page]="page()" />
    </section>
  `,
  styleUrl: './case-study-owner.scss',
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class CaseStudyOwnerPage {
  readonly owner = input.required<CaseStudyOwner>();
  readonly unit = input.required<string>();
  readonly page = input.required<number>();
  protected readonly api = withApiBase;
}
