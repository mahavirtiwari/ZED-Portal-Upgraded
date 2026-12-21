import { DatePipe } from '@angular/common';
import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TextPipe } from '../../content/page-text';
import { PORTAL_SYSTEM } from '../../portal-system';
import { PersonLink } from './person-link';
import { LinkCase, caseLink, levelTone, niceName, partWord } from './linkage.api';

/**
 * 2026-12-22 (approved "Open cases by status" redesign): one case as a small card, the same in every linkage panel list (an
 * organisation's statuses and "Find a case", a person's open cases, a unit's cases): the ZED ID (opens the case, as Monitoring),
 * the level chip in its colour, "since" the date it reached its status on the right, the unit in bold with its state, then the
 * people as label / name rows with small icons (each name opens that person's panel). No side stripe; long words wrap.
 */
@Component({
  selector: 'zed-link-case-card',
  imports: [RouterLink, DatePipe, TextPipe, PersonLink],
  templateUrl: './case-card.html',
  styleUrl: './case-card.scss',
})
export class LinkCaseCard {
  readonly item = input.required<LinkCase>();
  /** The login the panel shows (its own part is the "Part:" line, not a people row); '' for a unit. */
  readonly me = input('');
  /** The status chip (not inside a status of the organisation's list, which names it already). */
  readonly showStatus = input(false);
  /** A unit's cases: closed ones marked. */
  readonly showClosed = input(false);
  /** The organisation line (a unit's cases, or a person's case of another organisation). */
  readonly showOrg = input(false);

  protected readonly consultancy = PORTAL_SYSTEM === 'consultancy';
  protected readonly partWord = partWord;
  protected readonly link = computed(() => caseLink(this.item()));
  protected readonly tone = computed(() => levelTone(this.item().level, this.item().levelName));
  protected readonly state = computed(() => { const s = this.item().state; return s ? niceName(s) : ''; });
  private readonly meKey = computed(() => this.me().trim().toUpperCase());
  /** The case's people other than the panel's own login. */
  protected readonly others = computed(() => this.item().people.filter((p) => p.id.toUpperCase() !== this.meKey()));
  protected readonly myParts = computed(() => !this.meKey() ? '' : this.item().people.filter((p) => p.id.toUpperCase() === this.meKey()).map((p) => partWord(p.part)).join(', '));
}
