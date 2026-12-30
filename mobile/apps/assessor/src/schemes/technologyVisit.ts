/**
 * 2026-12-30 (the user, rule 64: "The rule will be similar as per the site assessment"): the visit of an application submitted since the
 * rule (backend SchemeVisit): punch in, photos of the unit, opening meeting, each technology on its own (the form's fields, its
 * invoice and documents, seven pictures, the label, its amount), one bank account, the result, punch out, preview and the Admin's checklist.
 * Here are the visit as shown (the server's answer with the phone's work over it) and the pure rules; the server checks the same ones
 * (SchemeVisitRules.VisitProblems). The earlier applications keep the visit of visits.ts.
 */
import {
  eligibleAmount,
  itemSlot,
  NOT_VALID,
  visitView,
  type Problem,
  type SavedPhoto,
  type SchemeDraft,
  type SchemeVisitAnswer,
  type SchemeVisitDetail,
  type ShownPhoto,
  type VisitEntry,
  type VisitPerson,
  type VisitView,
} from './visits';

export const isNewVisit = (v: { visitVersion?: number | null } | null | undefined) => (v?.visitVersion ?? 0) >= 2;

export const SITE_SECTION = '_site';
export const BANK_SECTION = '_bank';
export const SITE_PHOTOS_SLOT = itemSlot(SITE_SECTION, 0);
export const MEETING_SLOT = 'onsite/meeting';
export const PUNCH_OUT_SLOT = 'onsite/out';
/** The second selfie of a punch (sent with it, not stored as a photo of the application). */
export const TURNED_SLOT = 'onsite/turned';
export const BANK_ACCOUNT_PATH = '_bank/0/account';
export const BANK_CHEQUE_PATH = '_bank/0/cheque';

/** The pictures of a technology, one of each: five of the machine and two of its label. */
export const MACHINE_POINTS = ['front', 'side', 'place', 'panel', 'running'] as const;
export const LABEL_POINTS = ['plate', 'serial'] as const;
export type Point = (typeof MACHINE_POINTS)[number] | (typeof LABEL_POINTS)[number];
export const POINTS: readonly Point[] = [...MACHINE_POINTS, ...LABEL_POINTS];

export const pointSlot = (section: string, index: number, point: string) => `${itemSlot(section, index)}/${point}`;
/** "onsite/{section}/{index}" or "onsite/{section}/{index}/{point}" in its parts. */
export function slotParts(slot: string): { section: string; index: number; point?: string } | null {
  const m = /^onsite\/([^/]+)\/(\d+)(?:\/([a-z]+))?$/.exec(slot);
  return m ? { section: m[1]!, index: Number(m[2]), point: m[3] } : null;
}

export const entryKey = (section: string, index: number) => `${section}/${index}`;

export const MEETING_REMARKS_MAX = 500;
export const RESULT_REMARKS_MAX = 1000;
/** With the verifier (backend SchemeVisit.MaxParticipants). */
export const PARTICIPANTS_MAX = 15;

// ------------------------------------------------------------------ the label

const plain = (v: string | null | undefined) => (v ?? '').replace(/[^A-Za-z0-9]/g, '').toUpperCase();

/** The serial number as it is compared with other claims; null when it cannot tell one machine from another ("NA", "1"). */
export function serialKey(serial: string | null | undefined): string | null {
  const k = plain(serial);
  return k.length >= 4 && /\d/.test(k) ? k : null;
}

/** The label's text is the claim's, or part of it ("VX-45" in "Alpha VX-45"); null without one of them. */
export function labelMatches(label: string | null | undefined, claim: string | null | undefined): boolean | null {
  const a = plain(label);
  const b = plain(claim);
  if (!a || !b) return null;
  return a === b || (Math.min(a.length, b.length) >= 2 && (a.includes(b) || b.includes(a)));
}

// ------------------------------------------------------------------ an item's answers in the three tabs

export type AnswerGroups = { details: SchemeVisitAnswer[]; invoice: SchemeVisitAnswer[]; documents: SchemeVisitAnswer[]; claims: SchemeVisitAnswer[] };

const isInvoice = (a: SchemeVisitAnswer) => /invoice|\bbill\b/i.test(`${a.field} ${a.label}`);
export const isDocument = (a: SchemeVisitAnswer) => !!a.files?.length || ['document', 'documents', 'photo', 'photos', 'file', 'files'].includes((a.type ?? '').toLowerCase());

/** Every field of the Admin's form has a place: the invoice's, the other documents', the claimed amount's or the details'. */
export function groupAnswers(answers: readonly SchemeVisitAnswer[]): AnswerGroups {
  const g: AnswerGroups = { details: [], invoice: [], documents: [], claims: [] };
  for (const a of answers) (a.isClaim ? g.claims : isInvoice(a) ? g.invoice : isDocument(a) ? g.documents : g.details).push(a);
  return g;
}

// ------------------------------------------------------------------ the visit as shown

export type VisitItem = {
  key: string;
  section: string;
  index: number;
  title: string;
  technology: boolean;
  hasClaim: boolean;
  claimed: number;
  /** The verifier's amount, else the claimed one, else 0 while something of the item is Not valid. */
  verified: number;
  notValid: boolean;
  needsReason: boolean;
  /** It counts in the claim, so its pictures (and a technology's label) are needed. */
  needsPictures: boolean;
  entry: VisitEntry;
  makeMatches: boolean | null;
  modelMatches: boolean | null;
  serialUsedBy: string | null;
  answers: AnswerGroups;
  claimMake?: string | null;
  claimModel?: string | null;
};

export type TechVisitView = VisitView & {
  items: VisitItem[];
  meeting: { on: string | null; remarks: string; participants: VisitPerson[]; sent: boolean; local: string | null; name: string | null } | null;
  endedOn: string | null;
  punchedOut: boolean;
  opened: Set<string>;
  result: SchemeDraft['result'];
};

export function techVisitView(detail: SchemeVisitDetail, draft: SchemeDraft | null): TechVisitView {
  const base = visitView(detail, draft);
  const removed = new Set((draft?.removed ?? []).flatMap(r => [r.name, r.photoId].filter((x): x is string => !!x)));
  const mineNames = new Set((draft?.photos ?? []).map(p => p.name).filter(Boolean));
  const photos: Record<string, ShownPhoto[]> = {};
  const put = (slot: string, p: ShownPhoto) => (photos[slot] ??= []).push(p);
  const server: SavedPhoto[] = [...(detail.sitePhotos ?? []).map(p => ({ ...p, slot: SITE_PHOTOS_SLOT })), ...detail.items.flatMap(i => i.photos)];
  for (const p of server) if (!removed.has(p.name) && !mineNames.has(p.name)) put(p.slot, { key: 'server:' + p.name, local: false, name: p.name, uploaded: true, timeStamp: p.timeStamp });
  for (const p of draft?.photos ?? []) put(p.slot, { key: 'local:' + p.photoId, local: true, photoId: p.photoId, name: p.name, uploaded: p.uploaded, timeStamp: p.timeStamp });

  const items = detail.items.map<VisitItem>(slot => {
    const key = entryKey(slot.section, slot.index);
    const answers = groupAnswers(detail.sections.find(s => s.key === slot.section)?.items.find(i => i.index === slot.index)?.answers ?? []);
    const mine = draft?.entries?.[key];
    const entry = mine ?? slot.entry ?? {};
    const notValid = Object.entries(base.checks).some(([path, c]) => path.startsWith(key + '/') && c.status === NOT_VALID);
    const hasClaim = slot.claimed != null;
    const claimed = slot.claimed ?? 0;
    const verified = hasClaim ? (entry.amount ?? (notValid ? 0 : claimed)) : 0;
    const make = labelMatches(entry.make, slot.claimMake);
    return {
      key,
      section: slot.section,
      index: slot.index,
      title: slot.title,
      technology: !!slot.technology,
      hasClaim,
      claimed,
      verified,
      notValid,
      needsReason: hasClaim && (notValid || verified !== claimed),
      needsPictures: !hasClaim || verified > 0,
      entry,
      // The form's make and model may be one field: the label's make may be in the claimed model.
      makeMatches: make === null ? null : make || labelMatches(entry.make, slot.claimModel) === true,
      modelMatches: labelMatches(entry.model, slot.claimModel),
      // The server's answer is about the serial number it has.
      serialUsedBy: slot.serialUsedBy && serialKey(entry.serial) === serialKey(slot.entry?.serial) ? slot.serialUsedBy : null,
      answers,
      claimMake: slot.claimMake,
      claimModel: slot.claimModel,
    };
  });
  // The same machine twice in this claim (known on the phone, also offline).
  const seen = new Set<string>();
  for (const i of items) {
    const k = i.technology && i.needsPictures ? serialKey(i.entry.serial) : null;
    if (!k) continue;
    if (seen.has(k)) i.serialUsedBy ??= detail.zedId ?? '';
    seen.add(k);
  }

  const phone = draft?.meeting;
  const held = detail.meeting;
  const meeting: TechVisitView['meeting'] = phone
    ? { on: phone.at, remarks: phone.remarks, participants: phone.participants, sent: phone.sent, local: phone.photo.photoId, name: null }
    : held
      ? { on: held.on ?? null, remarks: held.remarks ?? '', participants: held.participants ?? [], sent: true, local: null, name: held.photo?.name ?? null }
      : null;
  const endedOn = detail.visitEndedOn ?? draft?.punchOut?.at ?? null;
  return { ...base, photos, items, meeting, endedOn, punchedOut: !!endedOn, opened: new Set(draft?.opened ?? []), result: draft?.result ?? null };
}

export const totals = (v: TechVisitView) => ({
  claimed: v.items.reduce((n, i) => n + i.claimed, 0),
  verified: v.items.reduce((n, i) => n + i.verified, 0),
});

export const eligibleOf = (v: TechVisitView) => eligibleAmount(totals(v).verified, v.detail.sharePercent, v.detail.maxAmount);

/** Valid and Not valid open only after every document of the answer was opened on this phone. */
export const documentsOpened = (v: TechVisitView, files: ReadonlyArray<{ name: string }> | null | undefined) => (files ?? []).every(f => v.opened.has(f.name));

// ------------------------------------------------------------------ rules

const photosOf = (v: TechVisitView, slot: string) => v.photos[slot] ?? [];
export const pointsTaken = (v: TechVisitView, i: VisitItem, points: readonly Point[] = POINTS) => points.filter(p => photosOf(v, pointSlot(i.section, i.index, p)).length > 0).length;
export const labelWritten = (e: VisitEntry) => !!e.make?.trim() && !!e.model?.trim() && !!e.serial?.trim();

/** An answer is done: checked, and with its remark when Not valid. */
const answered = (v: TechVisitView, path: string) => {
  const c = v.checks[path];
  return !!c?.status && (c.status !== NOT_VALID || !!(c.remarks ?? '').trim());
};

export function checkedOf(v: TechVisitView, answers: readonly SchemeVisitAnswer[]) {
  const asked = answers.filter(a => a.checkOnsite);
  return { done: asked.filter(a => answered(v, a.path)).length, total: asked.length };
}

/** What one item still needs. */
export function itemProblems(v: TechVisitView, i: VisitItem): Problem[] {
  const out: Problem[] = [];
  const mine = v.detail.places.filter(p => p.section === i.section && p.index === i.index);
  const left = mine.filter(p => !v.checks[p.path]?.status).length;
  if (left) out.push({ code: 'uncheckedItem', fields: { Count: left, Item: i.title } });
  if (mine.some(p => v.checks[p.path]?.status && !answered(v, p.path))) out.push({ code: 'remarkItem', fields: { Item: i.title } });
  if (i.needsReason && !i.entry.reason?.trim()) out.push({ code: 'amountReason', fields: { Item: i.title } });
  if (!i.needsPictures) return out;
  if (!i.technology) {
    const min = Math.max(0, v.detail.photosMin);
    if (photosOf(v, itemSlot(i.section, i.index)).length < min) out.push({ code: 'photos', fields: { Item: i.title, Min: min } });
    return out;
  }
  const missing = POINTS.length - pointsTaken(v, i);
  if (missing) out.push({ code: 'pictures', fields: { Item: i.title, Count: missing } });
  if (!labelWritten(i.entry)) out.push({ code: 'label', fields: { Item: i.title } });
  if (i.serialUsedBy != null) out.push({ code: 'serialUsed', fields: { Item: i.title, Unit: i.serialUsedBy } });
  return out;
}

export const siteDone = (v: TechVisitView) => photosOf(v, SITE_PHOTOS_SLOT).length >= (v.detail.sitePhotosMin ?? 2);

export const bankPlaces = (v: TechVisitView) => v.detail.places.filter(p => p.section === BANK_SECTION);

export function bankProblems(v: TechVisitView): Problem[] {
  const places = bankPlaces(v);
  const out: Problem[] = [];
  const left = places.filter(p => !v.checks[p.path]?.status).length;
  if (left) out.push({ code: 'uncheckedBank', fields: { Count: left } });
  if (places.some(p => v.checks[p.path]?.status && !answered(v, p.path))) out.push({ code: 'remarkBank' });
  return out;
}

/** What still stops the result: Recommend needs everything and the remarks; Reject only its reason and remarks (the unit may be closed). */
export function resultProblems(v: TechVisitView, decision: 'recommend' | 'reject', reason: string, remarks: string): Problem[] {
  if (!v.started) return [{ code: 'punchIn' }];
  if (decision === 'reject') {
    const out: Problem[] = [];
    if (Object.keys(v.checks).some(path => !answered(v, path))) out.push({ code: 'remark' });
    if (!reason.trim()) out.push({ code: 'reason' });
    if (!remarks.trim()) out.push({ code: 'remarks' });
    return out;
  }
  const out: Problem[] = [];
  if (!siteDone(v)) out.push({ code: 'sitePhotos', fields: { Min: v.detail.sitePhotosMin ?? 2 } });
  if (!v.meeting) out.push({ code: 'meeting' });
  for (const i of v.items) out.push(...itemProblems(v, i));
  out.push(...bankProblems(v));
  // An item of the claim that is wrong counts as Rs. 0; a wrong bank account or another section's answer stops the claim.
  const counted = new Set(v.items.filter(i => i.hasClaim).map(i => i.key));
  const wrong = v.detail.places.find(p => !counted.has(entryKey(p.section, p.index)) && v.checks[p.path]?.status === NOT_VALID);
  if (wrong) out.push({ code: 'bankNotValid', fields: { Item: wrong.label } });
  if (v.items.some(i => i.hasClaim) && totals(v).verified <= 0) out.push({ code: 'noAmount' });
  if (!remarks.trim()) out.push({ code: 'remarks' });
  return out;
}

export type StepKey = 'attendance' | 'site' | 'meeting' | 'items' | 'bank' | 'result' | 'out' | 'final';
export type StepState = 'done' | 'pending' | 'locked';

/** The steps of the visit in order; a step opens when the ones it needs are done. Reject is possible from the punch in on. */
export function visitSteps(v: TechVisitView): Array<{ key: StepKey; state: StepState }> {
  const state = (done: boolean, open: boolean): StepState => (done ? 'done' : open ? 'pending' : 'locked');
  const itemsDone = v.items.every(i => itemProblems(v, i).length === 0);
  const resultDone = !!v.result && resultProblems(v, v.result.decision, v.result.reason, v.remarks).length === 0;
  const site = siteDone(v);
  return [
    { key: 'attendance', state: state(v.started, true) },
    { key: 'site', state: state(site, v.started) },
    { key: 'meeting', state: state(!!v.meeting, v.started && site) },
    { key: 'items', state: state(!!v.meeting && itemsDone, !!v.meeting) },
    ...(bankPlaces(v).length ? [{ key: 'bank' as const, state: state(!!v.meeting && bankProblems(v).length === 0, !!v.meeting) }] : []),
    { key: 'result', state: state(resultDone, v.started) },
    { key: 'out', state: state(v.punchedOut, resultDone) },
    { key: 'final', state: state(false, v.punchedOut) },
  ];
}
