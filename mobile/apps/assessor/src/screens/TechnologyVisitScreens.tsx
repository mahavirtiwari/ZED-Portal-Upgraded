/**
 * 2026-12-30 (the user, rule 64; approved design technology-visit-design.html): the onsite visit of an incentive scheme like a site
 * assessment. Steps: attendance (two selfies, face check) → site photos → opening meeting (the verifier from the portal) → each
 * technology on its own (details, invoice and documents, seven pictures, its amount) → bank account → result → punch out → preview and
 * the Admin's checklist. No closing meeting. Everything is kept on the phone and synced by the queue; the final submission needs a
 * connection. The rules are in schemes/technologyVisit.ts; all wording: Admin → Texts (app.assessor.schemes.*).
 */
import React, { useEffect, useMemo, useRef, useState } from 'react';
import { Image, Pressable, StyleSheet, Text, View } from 'react-native';
import { isNetworkAvailable, isNetworkError, isSuccess, useBackHandler, useNavigation, useUi, type Coordinates, type RealMode, type SyncJob } from '@zed/shared';
import { useSa } from '../app/context';
import { useT } from '../content/texts';
import { useInlineCapture, type InlinePhoto } from '../photo/capture';
import { formatDate, formatDateTime } from '../portfolio';
import { isoLocal, SCHEME_JOBS } from '../schemes/schemeVisits';
import { problemText, useSchemeTexts } from '../schemes/texts';
import {
  BANK_ACCOUNT_PATH,
  BANK_CHEQUE_PATH,
  bankPlaces,
  bankProblems,
  checkedOf,
  documentsOpened,
  eligibleOf,
  itemProblems,
  LABEL_POINTS,
  MACHINE_POINTS,
  MEETING_REMARKS_MAX,
  PARTICIPANTS_MAX,
  pointSlot,
  POINTS,
  pointsTaken,
  RESULT_REMARKS_MAX,
  resultProblems,
  SITE_PHOTOS_SLOT,
  SITE_SECTION,
  siteDone,
  techVisitView,
  totals,
  visitSteps,
  type Point,
  type StepKey,
  type StepState,
  type TechVisitView,
  type VisitItem,
} from '../schemes/technologyVisit';
import {
  checklistProblems,
  itemSlot,
  NOT_VALID,
  parseAmount,
  photosLeft,
  rupees,
  VALID,
  type Problem,
  type SchemeVisitAnswer,
  type SchemeVisitDetail,
  type ShownPhoto,
  type VisitPerson,
} from '../schemes/visits';
import { syncSchemeVisits } from '../sync/queue';
import { Badge, C, Card, CharCounter, Field, HeroHeader, Page, SectionLabel, Strip, useBottomInset, z, ZButton, ZIcon, ZScroll, type IconName } from '../ui/zed';
import { retakeKind } from './AttendanceScreens';
import { base64Uri, nameKey, promptParticipant, useMeetingTexts } from './MeetingScreens';
import { DarkButton, openFile, useSavedText, type T } from './schemeVisitParts';

type Step = { name: 'steps' | 'attendance' | 'site' | 'meeting' | 'items' | 'bank' | 'result' | 'preview' | 'final' } | { name: 'item'; key: string; tab?: Tab };
type Tab = 'details' | 'documents' | 'pictures';

const REMARK_MAX = 1000;
const LABEL_MAX = 200;

/** What every step works with. */
type Visit = {
  v: TechVisitView;
  t: T;
  thumbs: Record<string, string>;
  /** The visit may be changed: open, and the result not submitted. */
  open: boolean;
  jobs: SyncJob[];
  go: (s: Step) => void;
  back: () => void;
  sync: () => void;
  /** The camera at the unit; `real`: a picture of a screen or a photo is not accepted. */
  shoot: (o?: { front?: boolean; real?: RealMode }) => Promise<InlinePhoto | null>;
  openPhoto: (p: { name?: string | null }) => void;
  openDocument: (f: { name: string; isPdf: boolean }) => void;
};

export function TechnologyVisit({ detail, online, jobs, thumbs, reload, onRetry }: { detail: SchemeVisitDetail; online: boolean; jobs: SyncJob[]; thumbs: Record<string, string>; reload: () => void; onRetry: () => void }) {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const t = useSchemeTexts();
  const { capture } = useInlineCapture();
  const lastCoords = useRef<Coordinates | null>(null);
  const [stack, setStack] = useState<Step[]>([{ name: 'steps' }]);
  const draft = app.schemes.draftOf(detail.applicationId);
  const v = useMemo(() => techVisitView(detail, draft), [detail, draft]);
  const step = stack[stack.length - 1]!;

  const back = () => (stack.length > 1 ? setStack(s => s.slice(0, -1)) : nav.pop());
  useBackHandler(() => {
    if (stack.length <= 1) return false;
    back();
    return true;
  });

  // The server says more once it has the punch (the face check) or a serial number (used in another claim): asked again then.
  const pendingPunch = jobs.some(j => j.kind === SCHEME_JOBS.start || j.kind === SCHEME_JOBS.out);
  const wasPunch = useRef(pendingPunch);
  const serials = detail.items.map(i => `${v.items.find(x => x.section === i.section && x.index === i.index)?.entry.serial ?? ''}|${i.entry?.serial ?? ''}`);
  const stale = serials.filter(s => s.split('|')[0] !== s.split('|')[1]).join(';');
  const asked = useRef('');
  useEffect(() => {
    if (jobs.length || !online) return void (wasPunch.current ||= pendingPunch);
    if (wasPunch.current || (stale && asked.current !== stale)) {
      wasPunch.current = false;
      asked.current = stale;
      reload();
    }
  }, [jobs.length, online, pendingPunch, stale, reload]);

  const visit: Visit = {
    v,
    t,
    thumbs,
    open: v.open,
    jobs,
    go: s => setStack(x => [...x, s]),
    back,
    sync: () => void syncSchemeVisits(app).catch(() => undefined),
    shoot: async (o = {}) => {
      const options = { ...o, coords: lastCoords.current };
      const shot = await capture(options);
      if (shot?.coords) lastCoords.current = shot.coords;
      return shot;
    },
    openPhoto: p => void (p.name && openFile(app, ui, t, detail.applicationId, p.name, false)),
    openDocument: f =>
      void openFile(app, ui, t, detail.applicationId, f.name, f.isPdf).then(ok => (ok ? app.schemes.markOpened(detail, f.name) : undefined)),
  };

  const failed = jobs.find(j => j.status === 'failed');
  const banner = (
    <>
      {!online ? <Strip text={t('visit.offline')} tone="info" /> : null}
      {failed ? (
        <View testID="visit-sync-failed">
          <Strip text={t('visit.syncFailed', { Error: failed.lastError ?? '' })} tone="danger" />
          <ZButton title={t('visit.retry')} small variant="outline" onPress={onRetry} style={{ marginBottom: 12 }} testID="visit-sync-retry" />
        </View>
      ) : jobs.length ? (
        <Strip text={t('visit.unsynced', { Count: jobs.length })} tone="warning" icon="sync" />
      ) : null}
      {!v.open ? <Strip text={t('visit.readOnly')} tone="success" icon="check" /> : null}
    </>
  );

  const item = step.name === 'item' ? v.items.find(i => i.key === step.key) : undefined;
  const title =
    step.name === 'steps' ? t('steps.title')
    : step.name === 'item' ? t(item?.technology === false ? 'items.oneOther' : 'items.one', { Number: v.items.findIndex(i => i.key === step.key) + 1, Total: v.items.length })
    : step.name === 'items' && !v.items.every(i => i.technology) ? t('items.otherTitle')
    : t(`${step.name}.title`);
  return (
    <Screen key={step.name === 'item' ? step.key : step.name} title={title} subtitle={detail.zedId} onBack={back} testID={`visit-${step.name}`}>
      {banner}
      {step.name === 'steps' ? <Steps visit={visit} /> : null}
      {step.name === 'attendance' ? <Attendance visit={visit} /> : null}
      {step.name === 'site' ? <SitePhotos visit={visit} /> : null}
      {step.name === 'meeting' ? <Meeting visit={visit} /> : null}
      {step.name === 'items' ? <Items visit={visit} /> : null}
      {step.name === 'item' && item ? <Item visit={visit} item={item} first={step.tab ?? 'details'} /> : null}
      {step.name === 'bank' ? <Bank visit={visit} /> : null}
      {step.name === 'result' ? <Result visit={visit} /> : null}
      {step.name === 'preview' ? <Preview visit={visit} /> : null}
      {step.name === 'final' ? <Final visit={visit} /> : null}
    </Screen>
  );
}

function Screen({ title, subtitle, onBack, children, testID }: { title: string; subtitle?: string | null; onBack: () => void; children: React.ReactNode; testID: string }) {
  const bottomInset = useBottomInset();
  return (
    <Page testID={testID}>
      <HeroHeader title={title} subtitle={subtitle} onBack={onBack} />
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]} keyboardShouldPersistTaps="handled">
        {children}
      </ZScroll>
    </Page>
  );
}

// ------------------------------------------------------------------ small parts

function Line({ label, value, testID }: { label: string; value: string; testID?: string }) {
  return (
    <View style={st.line}>
      <Text style={st.lineLabel}>{label}</Text>
      <Text style={st.lineValue} testID={testID}>
        {value}
      </Text>
    </View>
  );
}

/** What is still missing, one line each. */
function Missing({ problems, t, testID }: { problems: Problem[]; t: T; testID?: string }) {
  if (!problems.length) return null;
  return (
    <View style={st.missing} testID={testID}>
      <Text style={st.missingHead}>{t('decision.missing')}</Text>
      {problems.map(p => (
        <Text key={p.code + JSON.stringify(p.fields ?? {})} style={st.missingLine}>{`• ${problemText(t, p)}`}</Text>
      ))}
    </View>
  );
}

const money = (t: T, n: number) => t('amount.rupees', { Amount: rupees(n) });

/** Valid / Not valid, on one line; closed until the documents are opened. */
function Choice({ path, status, open, onChoose, t }: { path: string; status: string | null; open: boolean; onChoose: (s: typeof VALID | typeof NOT_VALID) => void; t: T }) {
  return (
    <View style={st.choices}>
      {([VALID, NOT_VALID] as const).map(s => {
        const on = status === s;
        const tone = s === VALID ? C.success : C.danger;
        return (
          <Pressable
            key={s}
            style={[st.choice, on ? { backgroundColor: tone, borderColor: tone } : null, !open && !on ? { opacity: 0.55 } : null]}
            onPress={open ? () => onChoose(s) : undefined}
            accessibilityRole="radio"
            accessibilityState={{ selected: on, disabled: !open }}
            testID={`visit-check-${path}-${s === VALID ? 'valid' : 'notvalid'}`}
          >
            <Text style={[st.choiceText, on ? { color: C.tInverse } : null]}>{s === VALID ? t('answers.valid') : t('answers.notValid')}</Text>
          </Pressable>
        );
      })}
    </View>
  );
}

/** One field, document or the account details: what the claim says, its documents, and the verifier's check with its remark. */
function CheckRow({ visit, path, label, value, files, desktop, note, check, last }: {
  visit: Visit;
  path: string;
  label: string;
  value?: string | null;
  files?: ReadonlyArray<{ name: string; isPdf: boolean }> | null;
  desktop?: string | null;
  note?: string | null;
  check: boolean;
  last?: boolean;
}) {
  const app = useSa();
  const { v, t, open } = visit;
  const status = v.checks[path]?.status ?? null;
  const opened = documentsOpened(v, files);
  const save = (s: typeof VALID | typeof NOT_VALID, remark?: string) => app.schemes.setCheck(v.detail, path, s, s === NOT_VALID ? (remark ?? v.checks[path]?.remarks ?? '') : null).then(visit.sync);
  const remark = useSavedText(v.checks[path]?.remarks ?? '', text => save(NOT_VALID, text));
  return (
    <View style={[st.row, last ? { borderBottomWidth: 0 } : null]} testID={`visit-row-${path}`}>
      <View style={st.rowLine}>
        <View style={st.rowText}>
          <Text style={st.rowLabel}>{label}</Text>
          {files?.length ? (
            files.map(f => (
              <Pressable key={f.name} style={st.file} onPress={() => visit.openDocument(f)} accessibilityRole="button" testID={`visit-file-${f.name}`}>
                <ZIcon name={f.isPdf ? 'document' : 'image'} size={20} color={C.info} />
                <Text style={st.fileText}>{v.opened.has(f.name) ? t('documents.opened') : t('documents.openFirst')}</Text>
              </Pressable>
            ))
          ) : (
            <Text style={st.rowValue}>{value || '—'}</Text>
          )}
          {note ? <Text style={z.muted}>{note}</Text> : null}
          {desktop ? <Text style={z.muted}>{t('answers.desktop', { Status: desktop === VALID ? t('answers.valid') : t('answers.notValid') })}</Text> : null}
        </View>
        {check ? <Choice path={path} status={status} open={open && v.started && opened} onChoose={s => void save(s)} t={t} /> : null}
      </View>
      {check && status === NOT_VALID ? (
        <Field
          label={t('answers.remark')}
          {...remark}
          multiline
          maxLength={REMARK_MAX}
          editable={open}
          error={!remark.value.trim() ? t('ready.remarkOne') : null}
          style={{ marginTop: 8, marginBottom: 0 }}
          testID={`visit-remark-${path}`}
        />
      ) : null}
    </View>
  );
}

function Answers({ visit, answers }: { visit: Visit; answers: SchemeVisitAnswer[] }) {
  const { t } = visit;
  return (
    <Card style={st.listCard}>
      {answers.map((a, i) => (
        <CheckRow
          key={a.path}
          visit={visit}
          path={a.path}
          label={a.label}
          value={a.value}
          files={a.files}
          desktop={a.desktop?.status}
          note={a.registeredOn ? t('answers.registered', { Date: formatDate(a.registeredOn) }) : null}
          check={!!a.checkOnsite}
          last={i === answers.length - 1}
        />
      ))}
    </Card>
  );
}

/** A picture's tile: the picture (or its place on the server), or the dashed box to take it. */
function PhotoTile({ visit, photo, label, onTake, onRemove, testID }: { visit: Visit; photo?: ShownPhoto; label: string; onTake?: () => void; onRemove?: () => void; testID: string }) {
  const { t, thumbs } = visit;
  const image = photo?.photoId ? thumbs[photo.photoId] : null;
  return (
    <View style={st.tileBox} testID={testID}>
      <Pressable
        style={[st.tile, !photo ? st.tileEmpty : null]}
        onPress={photo && !photo.local ? () => visit.openPhoto(photo) : onTake}
        disabled={!onTake && (!photo || photo.local)}
        accessibilityRole="button"
        accessibilityLabel={label}
        testID={`${testID}-tap`}
      >
        {image ? (
          <Image source={{ uri: base64Uri(image) }} style={StyleSheet.absoluteFill} resizeMode="cover" testID={`${testID}-image`} />
        ) : photo ? (
          <>
            <ZIcon name="image" size={22} color={C.tMuted} />
            {!photo.local ? <Text style={st.tileNote}>{t('photos.onServer')}</Text> : null}
          </>
        ) : (
          <ZIcon name="camera" size={24} color={C.primaryText} />
        )}
        {photo ? (
          <View style={[st.tick, !photo.uploaded ? { backgroundColor: C.warning } : null]}>
            <ZIcon name={photo.uploaded ? 'check' : 'sync'} size={11} color={C.tInverse} strokeWidth={2.6} />
          </View>
        ) : null}
      </Pressable>
      <Text style={st.tileLabel}>{label}</Text>
      {photo && (onRemove ?? onTake) ? (
        <Pressable onPress={onRemove ?? onTake} hitSlop={6} accessibilityRole="button" testID={`${testID}-again`}>
          <Text style={st.link}>{onRemove ? t('photos.remove') : t('start.retake')}</Text>
        </Pressable>
      ) : null}
    </View>
  );
}

// ------------------------------------------------------------------ 1. the steps

const STEP_ICONS: Record<StepKey, IconName> = { attendance: 'calendar', site: 'camera', meeting: 'users', items: 'settings', bank: 'document', result: 'flag', out: 'logout', final: 'check' };

function Steps({ visit }: { visit: Visit }) {
  const ui = useUi();
  const { v, t } = visit;
  const d = v.detail;
  const technologies = v.items.every(i => i.technology);
  const steps = visitSteps(v);
  const doneItems = v.items.filter(i => itemProblems(v, i).length === 0).length;
  const tone = (s: StepState) => (s === 'done' ? 'success' : s === 'pending' ? 'primary' : 'neutral');
  const press = (key: StepKey, state: StepState) => {
    if (state === 'locked') return ui.toast(t(`steps.need.${key}`), { long: true });
    visit.go({ name: key === 'out' ? 'attendance' : key === 'final' ? 'preview' : key });
  };
  return (
    <>
      <Card testID="visit-unit">
        <Text style={z.h2}>{d.unitName || d.zedId}</Text>
        {d.address ? <Text style={[z.sub, { marginTop: 2, marginBottom: 8 }]}>{d.address}</Text> : null}
        <Line label={t('steps.scheme')} value={d.schemeName ?? ''} />
        <Line label={t('steps.verifier')} value={t('steps.verifierName', { Name: d.verifierName ?? '' })} testID="visit-verifier" />
        <Line label={technologies ? t('items.title') : t('items.otherTitle')} value={String(v.items.length)} />
        <Line label={t('amount.claimed')} value={money(t, totals(v).claimed)} />
      </Card>
      <SectionLabel label={t('steps.heading')} />
      <Card style={st.listCard}>
        {steps.map((s, i) => {
          const locked = s.state === 'locked';
          const label =
            s.state === 'done' ? t('steps.done')
            : locked ? t('steps.locked')
            : s.key === 'items' && v.items.length > 1 ? t('steps.count', { Done: doneItems, Total: v.items.length })
            : t('steps.pending');
          return (
            <Pressable key={s.key} style={[st.step, i === steps.length - 1 ? { borderBottomWidth: 0 } : null]} onPress={() => press(s.key, s.state)} accessibilityRole="button" testID={`visit-step-${s.key}`}>
              <View style={[st.stepIcon, locked ? { backgroundColor: C.muted } : null]}>
                <ZIcon name={STEP_ICONS[s.key]} size={18} color={locked ? C.tMuted : C.primaryText} />
              </View>
              <View style={{ flex: 1, marginRight: 8 }}>
                <Text style={[st.stepTitle, locked ? { color: C.tMuted } : null]}>{s.key === 'items' && !technologies ? t('items.otherTitle') : t(`steps.${s.key}`)}</Text>
                <Text style={z.muted}>{t(`steps.${s.key}Note`)}</Text>
              </View>
              <Badge label={label} tone={tone(s.state)} soft testID={`visit-state-${s.key}`} />
            </Pressable>
          );
        })}
      </Card>
      {v.started && !v.meeting ? <Text style={z.muted}>{t('steps.rejectNote')}</Text> : null}
    </>
  );
}

// ------------------------------------------------------------------ 2. punch in and punch out

function Attendance({ visit }: { visit: Visit }) {
  const app = useSa();
  const ui = useUi();
  const tApp = useT();
  const { v, t, jobs, thumbs } = visit;
  const d = v.detail;
  const draft = v.draft;
  // A punch the server refused (an old app, a wrong time) is taken again.
  const refused = (kind: string) => jobs.some(j => j.kind === kind && j.status === 'failed');
  const inAgain = !!draft?.selfie && !draft.startSent && refused(SCHEME_JOBS.start);
  const outAgain = !!draft?.punchOut && !draft.punchOut.sent && refused(SCHEME_JOBS.out);
  const way: 'in' | 'out' = !v.started || inAgain ? 'in' : 'out';
  const outState = visitSteps(v).find(s => s.key === 'out')!.state;
  const active = visit.open && (way === 'in' || outAgain || outState === 'pending');
  const [selfie, setSelfie] = useState<InlinePhoto | null>(null);
  const [turned, setTurned] = useState<InlinePhoto | null>(null);
  const [tries, setTries] = useState(0);
  const [retake, setRetake] = useState<{ kind: string; attempt: number; of: number } | null>(null);

  const takeTurned = async () => {
    const shot = await visit.shoot({ front: true });
    if (shot) setTurned(shot);
  };
  const take = async () => {
    const shot = await visit.shoot({ front: true });
    if (!shot) return;
    setSelfie(shot);
    setTurned(null);
    ui.alert(tApp('punch.turn.title'), tApp('punch.turn.text'), [{ text: tApp('punch.turn.go'), onPress: () => void takeTurned() }], false);
  };

  const photo = (p: InlinePhoto, photoId: string) => ({ photoId, photo: p.base64, timeStamp: p.timeStamp, latitude: String(p.coords?.latitude ?? ''), longitude: String(p.coords?.longitude ?? '') });

  /** As the site assessment's punch: the selfies are checked first; after the Admin's number of retakes the punch goes on, flagged. */
  const punch = async () => {
    if (!selfie || !turned) return ui.toast(t('attendance.needBoth'));
    const attempt = tries + 1;
    if (await isNetworkAvailable()) {
      ui.showLoading();
      try {
        const r = await app.schemeApi.schemeCheckFace({ saId: app.assessor?.assessorId ?? '', applicationId: d.applicationId, selfie: photo(selfie, 'check'), turned: photo(turned, 'check-turned'), attempt });
        if (isSuccess(r) && r.retake) {
          setTries(attempt);
          setRetake({ kind: retakeKind(r.faceStatus), attempt: attempt + 1, of: Math.max(r.attemptsAllowed ?? 0, attempt + 1) });
          setSelfie(null);
          setTurned(null);
          return;
        }
      } catch {
        // No answer: the punch goes on and the server checks the selfies when it has them.
      } finally {
        ui.hideLoading();
      }
    }
    if (way === 'in') await app.schemes.punchIn(d, selfie, turned);
    else await app.schemes.punchOut(d, selfie, turned);
    setSelfie(null);
    setTurned(null);
    setTries(0);
    setRetake(null);
    visit.sync();
    ui.toast(way === 'in' ? t('attendance.inDone') : t('attendance.outDone'));
  };

  const shown = active ? { front: selfie?.base64, turned: turned?.base64 } : v.punchedOut && draft?.punchOut
    ? { front: thumbs[draft.punchOut.selfie.photoId], turned: thumbs[draft.punchOut.turned.photoId] }
    : { front: draft?.selfie ? thumbs[draft.selfie.photoId] : undefined, turned: draft?.turned ? thumbs[draft.turned.photoId] : undefined };
  const face = v.punchedOut ? d.faceOut : d.faceIn;
  const time = (iso: string | null) => (iso ? formatDateTime(iso) : '');
  const tile = (key: 'front' | 'turned', label: string, onPress: () => void) => (
    <Pressable style={st.selfie} onPress={active ? onPress : undefined} disabled={!active} accessibilityRole="button" accessibilityLabel={label} testID={`visit-selfie-${key}`}>
      <View style={st.selfieRound}>
        {shown[key] ? <Image source={{ uri: base64Uri(shown[key]!) }} style={st.selfieImage} resizeMode="cover" testID={`visit-selfie-${key}-image`} /> : <ZIcon name={active ? 'camera' : 'user'} size={30} color={active ? C.primaryText : C.tMuted} />}
      </View>
      <Text style={st.selfieLabel}>{label}</Text>
      {active ? <Text style={st.link}>{shown[key] ? t('start.retake') : t('start.capture')}</Text> : null}
    </Pressable>
  );
  const button = (which: 'in' | 'out') => {
    const on = which === 'in' ? (inAgain ? null : v.startedOn) : outAgain ? null : v.endedOn;
    const mine = active && way === which;
    const sub = on ? time(on) : mine ? t('attendance.tap') : which === 'out' ? (v.punchedOut ? '' : t('attendance.outLocked')) : '';
    return (
      <DarkButton
        title={`${t(`attendance.${which}`)}${sub ? `\n${sub}` : ''}`}
        ready={!!on || (mine && !!selfie && !!turned)}
        outline={!!on}
        onPress={() => (mine ? void punch() : on ? undefined : ui.toast(t('steps.need.out'), { long: true }))}
        style={{ flex: 1 }}
        testID={`visit-punch-${which}`}
      />
    );
  };
  return (
    <>
      {active && selfie?.coords ? <Strip text={t('attendance.atUnit')} tone="success" icon="check" /> : null}
      <Card>
        <Text style={z.title}>{active ? t('attendance.selfieHeading') : v.punchedOut ? t('attendance.out') : t('attendance.in')}</Text>
        <View style={st.two}>
          {tile('front', t('attendance.front'), () => void take())}
          {tile('turned', t('attendance.turned'), () => void (selfie ? takeTurned() : take()))}
        </View>
        {retake ? (
          <View testID="visit-face-retake">
            <Strip tone="warning" icon="camera" title={tApp(`punch.face.${retake.kind}Title`)} text={tApp(`punch.face.${retake.kind}`, { Attempt: retake.attempt, Attempts: retake.of })} />
          </View>
        ) : null}
        {!active && face === 'Match' ? <Strip text={t('attendance.faceOk')} tone="success" icon="check" /> : null}
        {!active && face && face !== 'Match' && face !== 'NoReference' && face !== 'Error' ? <Strip text={t('attendance.faceFlagged')} tone="warning" /> : null}
      </Card>
      <Card>
        <Text style={[z.title, { marginBottom: 10 }]}>{t('attendance.today', { Date: formatDate(isoLocal(new Date())) })}</Text>
        <View style={{ flexDirection: 'row', gap: 10 }}>
          {button('in')}
          {button('out')}
        </View>
      </Card>
      <Strip text={t('attendance.note')} tone="neutral" icon="map-pin" />
    </>
  );
}

// ------------------------------------------------------------------ site photos

function SitePhotos({ visit }: { visit: Visit }) {
  const app = useSa();
  const ui = useUi();
  const { v, t } = visit;
  const shown = v.photos[SITE_PHOTOS_SLOT] ?? [];
  const min = v.detail.sitePhotosMin ?? 2;
  const max = v.detail.sitePhotosMax ?? 5;
  const add = async () => {
    const shot = await visit.shoot({ real: 'exterior' });
    if (!shot) return;
    await app.schemes.addPhoto(v.detail, SITE_SECTION, 0, shot);
    if (shot.real === 'unsure') ui.toast(t('site.notConfirmed'), { long: true });
    visit.sync();
  };
  const remove = (p: ShownPhoto) => confirmRemove(ui, t, () => app.schemes.removePhoto(v.detail, SITE_PHOTOS_SLOT, p).then(visit.sync));
  const done = siteDone(v);
  return (
    <>
      <Text style={[z.sub, { marginBottom: 12 }]}>{t('site.note', { Min: min, Max: max })}</Text>
      <View style={st.grid}>
        {shown.map((p, i) => (
          <PhotoTile key={p.key} visit={visit} photo={p} label={t('site.photo', { Number: i + 1 })} onRemove={visit.open ? () => remove(p) : undefined} testID={`visit-site-${i}`} />
        ))}
        {visit.open && shown.length < max ? <PhotoTile visit={visit} label={t('photos.take')} onTake={() => void add()} testID="visit-site-add" /> : null}
      </View>
      <Strip text={t('photos.count', { Taken: shown.length, Min: min, Max: max })} tone={done ? 'success' : 'warning'} icon={done ? 'check' : 'info'} />
      <Text style={[z.muted, { marginBottom: 14 }]}>{t('camera.only')}</Text>
      <DarkButton title={t('site.save')} ready={done} onPress={() => (done ? visit.back() : ui.toast(t('ready.sitePhotos', { Min: min })))} testID="visit-site-done" />
    </>
  );
}

const confirmRemove = (ui: ReturnType<typeof useUi>, t: T, remove: () => Promise<unknown>) =>
  ui.alert(t('photos.removeTitle'), null, [
    { text: t('confirm.cancel'), style: 'cancel' },
    { text: t('photos.remove'), style: 'destructive', onPress: () => void remove().catch(() => undefined) },
  ]);

// ------------------------------------------------------------------ 3. opening meeting

function Meeting({ visit }: { visit: Visit }) {
  const app = useSa();
  const ui = useUi();
  const tm = useMeetingTexts();
  const { v, t, thumbs } = visit;
  const verifier: VisitPerson = { name: v.detail.verifierName ?? '', designation: t('meeting.verifier'), verifier: true };
  const refused = visit.jobs.some(j => j.kind === SCHEME_JOBS.meeting && j.status === 'failed');
  const held = v.meeting;
  const editing = visit.open && (!held || (!held.sent && refused));
  const [people, setPeople] = useState<VisitPerson[]>(() => (held && editing ? held.participants.filter(p => !p.verifier) : []));
  const [photo, setPhoto] = useState<InlinePhoto | null>(null);
  const [remarks, setRemarks] = useState(held?.remarks ?? '');
  const [openedAt] = useState(() => isoLocal(new Date()));
  const list = editing ? [verifier, ...people] : held?.participants ?? [];
  const add = async () => {
    if (list.length >= PARTICIPANTS_MAX) return ui.toast(t('meeting.max', { Max: PARTICIPANTS_MAX }));
    const p = await promptParticipant(ui, tm);
    const name = (p?.name ?? '').trim();
    const designation = (p?.designation ?? '').trim();
    if (!name || !designation) return;
    if (nameKey(name) === nameKey(verifier.name)) return ui.toast(t('meeting.verifierThere'));
    setPeople(now => [...now, { name, designation }]);
  };
  const missing = !people.length ? t('meeting.needUnit') : !photo ? tm('noOpenPhoto') : !remarks.trim() ? tm('noRemarks') : null;
  const submit = async () => {
    if (missing || !photo) return ui.toast(missing ?? '', { long: true });
    await app.schemes.submitMeeting(v.detail, photo, [verifier, ...people], remarks.trim());
    visit.sync();
    ui.toast(tm('submitted'));
    visit.back();
  };
  const local = held?.local ? thumbs[held.local] : undefined;
  const uri = photo ? base64Uri(photo.base64) : !editing && local ? base64Uri(local) : null;
  return (
    <>
      <Card>
        <View style={z.rowCenter}>
          <ZIcon name="calendar" size={18} color={C.primaryText} />
          <View style={{ marginLeft: 10, flex: 1 }}>
            <Text style={z.muted}>{t('meeting.time')}</Text>
            <Text style={z.title}>{formatDateTime(held && !editing ? held.on : openedAt)}</Text>
          </View>
        </View>
      </Card>
      <SectionLabel
        label={t('meeting.participants')}
        right={editing ? (
          <Pressable onPress={() => void add()} hitSlop={10} accessibilityRole="button" testID="visit-participant-add">
            <Text style={st.addLink}>{t('meeting.add')}</Text>
          </Pressable>
        ) : undefined}
      />
      <Card style={st.listCard}>
        {list.map((p, i) => (
          <View key={`${p.name}-${i}`} style={[st.step, i === list.length - 1 ? { borderBottomWidth: 0 } : null]} testID={`visit-participant-${i}`}>
            <View style={st.initials}>
              <Text style={st.initialsText}>{p.name.split(/\s+/).filter(Boolean).slice(0, 2).map(x => x[0]!.toUpperCase()).join('')}</Text>
            </View>
            <View style={{ flex: 1, marginRight: 8 }}>
              <Text style={st.stepTitle}>{p.name}</Text>
              <Text style={z.muted}>{p.designation}</Text>
            </View>
            {p.verifier ? (
              <Badge label={t('meeting.fixed')} tone="neutral" soft testID="visit-participant-fixed" />
            ) : editing ? (
              <Pressable onPress={() => setPeople(now => now.filter((_, n) => n !== i - 1))} hitSlop={10} accessibilityLabel={t('photos.remove')} testID={`visit-participant-${i}-remove`}>
                <ZIcon name="close" size={18} color={C.danger} />
              </Pressable>
            ) : null}
          </View>
        ))}
      </Card>
      {editing ? <Text style={[z.muted, { marginBottom: 12 }]}>{t('meeting.note')}</Text> : null}
      <SectionLabel label={t('meeting.photo')} />
      <Card>
        {uri ? <Image source={{ uri }} style={st.groupPhoto} resizeMode="cover" testID="visit-meeting-image" /> : null}
        {!editing && !uri && held?.name ? <DarkButton title={t('photos.onServer')} outline icon="image" onPress={() => visit.openPhoto(held)} testID="visit-meeting-open" /> : null}
        {photo ? <Text style={[z.muted, { marginVertical: 8 }]}>{t('meeting.photoTaken', { Time: photo.timeStamp })}</Text> : null}
        {editing ? <DarkButton title={photo ? t('start.retake') : t('photos.take')} outline icon="camera" onPress={() => void visit.shoot().then(p => p && setPhoto(p))} testID="visit-meeting-photo" /> : null}
      </Card>
      <SectionLabel label={t('meeting.remarks')} right={editing ? <CharCounter used={remarks.length} limit={MEETING_REMARKS_MAX} /> : undefined} />
      <Field value={editing ? remarks : held?.remarks ?? ''} onChangeText={setRemarks} multiline maxLength={MEETING_REMARKS_MAX} editable={editing} placeholder={tm('remarksPlaceholder')} testID="visit-meeting-remarks" />
      {editing ? <DarkButton title={t('meeting.submit')} ready={!missing} onPress={() => void submit()} testID="visit-meeting-submit" /> : null}
    </>
  );
}

// ------------------------------------------------------------------ 4 to 7. the technologies

/** "Valid", "Changed" … of an item in the list. */
function itemLines(v: TechVisitView, i: VisitItem, t: T) {
  const details = checkedOf(v, i.answers.details);
  const documents = checkedOf(v, [...i.answers.invoice, ...i.answers.documents]);
  const pictures = i.technology ? { done: pointsTaken(v, i), total: POINTS.length } : { done: (v.photos[itemSlot(i.section, i.index)] ?? []).length, total: v.detail.photosMin };
  const of = (x: { done: number; total: number }) => t('items.of', { Done: x.done, Total: x.total });
  return { details: details.done >= details.total ? t('steps.done') : of(details), documents: of(documents), pictures: i.needsPictures ? of(pictures) : t('items.notNeeded') };
}

function Items({ visit }: { visit: Visit }) {
  const { v, t } = visit;
  const sum = totals(v);
  const done = (i: VisitItem) => itemProblems(v, i).length === 0;
  return (
    <>
      <Text style={[z.sub, { marginBottom: 12 }]}>{t('items.note')}</Text>
      {v.items.map((i, n) => {
        const lines = itemLines(v, i, t);
        const ok = done(i);
        return (
          <Card key={i.key} onPress={() => visit.go({ name: 'item', key: i.key })} testID={`visit-item-${i.key}`}>
            <View style={[z.rowBetween, { gap: 8, marginBottom: 8 }]}>
              <Text style={[z.title, { flex: 1 }]}>{`${n + 1}. ${i.title}`}</Text>
              <Badge label={ok ? t('steps.done') : t('steps.pending')} tone={ok ? 'success' : 'primary'} soft testID={`visit-item-state-${i.key}`} />
            </View>
            <Line label={t('tabs.details')} value={lines.details} />
            <Line label={t('items.documents')} value={lines.documents} />
            <Line label={t('tabs.pictures')} value={lines.pictures} />
            {i.hasClaim ? (
              <>
                <Line label={t('amount.claimed')} value={money(t, i.claimed)} />
                <Line label={t('amount.verifiedShort')} value={ok || i.verified !== i.claimed ? money(t, i.verified) : t('steps.pending')} testID={`visit-item-verified-${i.key}`} />
              </>
            ) : null}
          </Card>
        );
      })}
      <Card>
        <Line label={t('amount.totalClaimed')} value={money(t, sum.claimed)} />
        <Line label={t('amount.totalSoFar')} value={money(t, v.items.filter(done).reduce((s, i) => s + i.verified, 0))} testID="visit-total-so-far" />
      </Card>
      <DarkButton title={t('items.back')} onPress={visit.back} testID="visit-items-done" />
    </>
  );
}

function Item({ visit, item, first }: { visit: Visit; item: VisitItem; first: Tab }) {
  const ui = useUi();
  const { v, t } = visit;
  const [tab, setTab] = useState<Tab>(first);
  const problems = itemProblems(v, item);
  const left = item.technology && item.needsPictures ? POINTS.length - pointsTaken(v, item) : 0;
  const g = item.answers;
  return (
    <>
      <View style={st.tabs}>
        {(['details', 'documents', 'pictures'] as const).map(x => (
          <Pressable key={x} style={[st.tab, tab === x ? st.tabOn : null]} onPress={() => setTab(x)} accessibilityRole="tab" accessibilityState={{ selected: tab === x }} testID={`visit-tab-${x}`}>
            <Text style={[st.tabText, tab === x ? { color: C.tPrimary, fontWeight: '700' } : null]}>{t(`tabs.${x}`)}</Text>
          </Pressable>
        ))}
      </View>
      <Text style={[z.title, { marginBottom: 10 }]}>{item.title}</Text>
      {tab === 'details' ? (
        <>
          {g.details.length ? <Answers visit={visit} answers={g.details} /> : null}
          {item.hasClaim ? <Amount visit={visit} item={item} /> : null}
        </>
      ) : null}
      {tab === 'documents' ? (
        <>
          {g.invoice.length ? <SectionLabel label={t('documents.invoice')} /> : null}
          {g.invoice.length ? <Answers visit={visit} answers={g.invoice} /> : null}
          {g.documents.length ? <SectionLabel label={t('documents.other')} /> : null}
          {g.documents.length ? <Answers visit={visit} answers={g.documents} /> : null}
          {!g.invoice.length && !g.documents.length ? <Strip text={t('documents.none')} tone="neutral" /> : <Text style={[z.muted, { marginBottom: 14 }]}>{t('documents.note')}</Text>}
        </>
      ) : null}
      {tab === 'pictures' ? item.technology ? <TechnologyPictures visit={visit} item={item} /> : <ItemPhotos visit={visit} item={item} /> : null}
      <Missing problems={problems} t={t} testID="visit-item-missing" />
      <DarkButton
        title={left ? t('items.saveLeft', { Count: left }) : t('items.save')}
        ready={!problems.length}
        onPress={() => (problems.length ? ui.toast(problemText(t, problems[0]!), { long: true }) : visit.back())}
        style={{ marginTop: 12 }}
        testID="visit-item-save"
      />
    </>
  );
}

const plainAmount = (n: number) => String(Math.round(n * 100) / 100);

/** The claimed amount and the verifier's: more or less than claimed, with the reason; a wrong technology is Rs. 0. */
function Amount({ visit, item }: { visit: Visit; item: VisitItem }) {
  const app = useSa();
  const { v, t, open } = visit;
  const save = (patch: Parameters<typeof app.schemes.setEntry>[3]) => app.schemes.setEntry(v.detail, item.section, item.index, patch).then(visit.sync);
  const amount = useSavedText(plainAmount(item.verified), text => {
    const n = text ? parseAmount(text) : item.claimed;
    // Not a number: nothing is saved and the box says so.
    if (n === null) return;
    void save({ amount: n === (item.notValid ? 0 : item.claimed) ? null : n });
  });
  const reason = useSavedText(item.entry.reason ?? '', text => save({ reason: text || null }));
  const wrong = amount.value.trim() !== '' && parseAmount(amount.value) === null;
  return (
    <Card testID="visit-amount">
      <Text style={[z.title, { marginBottom: 8 }]}>{t('amount.heading')}</Text>
      {item.answers.claims.map(a => (
        <Line key={a.path} label={t('amount.claimedField', { Field: a.label })} value={money(t, Number(a.value) || 0)} />
      ))}
      {item.notValid && !item.entry.amount ? <Text style={[z.muted, { marginVertical: 6 }]}>{t('amount.zeroNote')}</Text> : null}
      <Field label={t('amount.verified')} {...amount} keyboardType="decimal-pad" maxLength={14} editable={open} error={wrong ? t('amount.invalid') : null} style={{ marginTop: 10 }} testID="visit-amount-verified" />
      {item.needsReason ? (
        <Field label={t('amount.reason')} {...reason} multiline maxLength={REMARK_MAX} editable={open} error={!reason.value.trim() ? t('amount.reasonNeeded') : null} style={{ marginBottom: 0 }} testID="visit-amount-reason" />
      ) : (
        <Text style={z.muted}>{t('amount.note')}</Text>
      )}
    </Card>
  );
}

function TechnologyPictures({ visit, item }: { visit: Visit; item: VisitItem }) {
  const app = useSa();
  const { v, t, open } = visit;
  const shown = (p: Point) => v.photos[pointSlot(item.section, item.index, p)] ?? [];
  const take = async (p: Point) => {
    const old = shown(p);
    const shot = await visit.shoot({ real: p === 'plate' || p === 'serial' ? 'label' : true });
    if (!shot) return;
    await app.schemes.setPoint(v.detail, item.section, item.index, p, shot, old);
    visit.sync();
  };
  const tiles = (points: readonly Point[], from: number) => (
    <View style={st.grid}>
      {points.map((p, i) => (
        <PhotoTile key={p} visit={visit} photo={shown(p).at(-1)} label={`${from + i}. ${t(`points.${p}`)}`} onTake={open ? () => void take(p) : undefined} testID={`visit-point-${p}`} />
      ))}
    </View>
  );
  const save = (patch: Parameters<typeof app.schemes.setEntry>[3]) => app.schemes.setEntry(v.detail, item.section, item.index, patch).then(visit.sync);
  const make = useSavedText(item.entry.make ?? '', text => save({ make: text || null }));
  const model = useSavedText(item.entry.model ?? '', text => save({ model: text || null }));
  const serial = useSavedText(item.entry.serial ?? '', text => save({ serial: text || null }));
  const claim = [item.claimMake, item.claimModel].filter(Boolean).join(', ');
  const differs = item.makeMatches === false || item.modelMatches === false;
  const matches = !differs && item.makeMatches !== null && item.modelMatches !== null;
  return (
    <>
      {!item.needsPictures ? <Strip text={t('pictures.notNeeded')} tone="info" /> : null}
      <SectionLabel label={t('pictures.machine')} right={<Text style={z.sub}>{t('items.of', { Done: pointsTaken(v, item, MACHINE_POINTS), Total: MACHINE_POINTS.length })}</Text>} />
      {tiles(MACHINE_POINTS, 1)}
      <SectionLabel label={t('pictures.label')} right={<Text style={z.sub}>{t('items.of', { Done: pointsTaken(v, item, LABEL_POINTS), Total: LABEL_POINTS.length })}</Text>} />
      {tiles(LABEL_POINTS, MACHINE_POINTS.length + 1)}
      <Text style={[z.muted, { marginBottom: 12 }]}>{t('camera.only')}</Text>
      <SectionLabel label={t('pictures.written')} />
      <Card>
        <Field label={t('pictures.make')} {...make} maxLength={LABEL_MAX} editable={open} testID="visit-label-make" />
        <Field label={t('pictures.model')} {...model} maxLength={LABEL_MAX} editable={open} testID="visit-label-model" />
        <Field label={t('pictures.serial')} {...serial} maxLength={LABEL_MAX} autoCapitalize="characters" editable={open} style={{ marginBottom: 0 }} testID="visit-label-serial" />
      </Card>
      {matches ? <Strip text={t('pictures.match')} tone="success" icon="check" /> : null}
      {differs ? <Strip text={t('pictures.differ', { Claim: claim })} tone="warning" /> : null}
      {item.serialUsedBy != null ? <Strip text={t('ready.serialUsed', { Item: item.title, Unit: item.serialUsedBy })} tone="danger" /> : null}
    </>
  );
}

/** The photos of an item that is not a technology: the scheme's minimum to maximum. */
function ItemPhotos({ visit, item }: { visit: Visit; item: VisitItem }) {
  const app = useSa();
  const ui = useUi();
  const { v, t, open } = visit;
  const slot = itemSlot(item.section, item.index);
  const shown = v.photos[slot] ?? [];
  const add = async () => {
    const shot = await visit.shoot({ real: true });
    if (!shot) return;
    await app.schemes.addPhoto(v.detail, item.section, item.index, shot);
    visit.sync();
  };
  return (
    <>
      <SectionLabel label={t('photos.heading')} right={<Text style={z.sub}>{t('photos.count', { Taken: shown.length, Min: v.detail.photosMin, Max: v.detail.photosMax })}</Text>} />
      <View style={st.grid}>
        {shown.map((p, i) => (
          <PhotoTile key={p.key} visit={visit} photo={p} label={t('site.photo', { Number: i + 1 })} onRemove={open ? () => confirmRemove(ui, t, () => app.schemes.removePhoto(v.detail, slot, p).then(visit.sync)) : undefined} testID={`visit-photo-${i}`} />
        ))}
        {open && photosLeft(v, slot) > 0 ? <PhotoTile visit={visit} label={t('photos.take')} onTake={() => void add()} testID="visit-photo-add" /> : null}
      </View>
    </>
  );
}

// ------------------------------------------------------------------ 10. bank account

function Bank({ visit }: { visit: Visit }) {
  const ui = useUi();
  const { v, t } = visit;
  const b = v.detail.bank;
  const asked = new Set(bankPlaces(v).map(p => p.path));
  const problems = bankProblems(v);
  const wrong = [...asked].some(p => v.checks[p]?.status === NOT_VALID);
  return (
    <>
      <Card>
        <Line label={t('bank.holder')} value={b?.unitName ?? '—'} />
        <Line label={t('bank.account')} value={b?.accountNo ?? '—'} testID="visit-bank-account" />
        <Line label={t('bank.ifsc')} value={b?.ifscCode ?? '—'} />
        <Line label={t('bank.branch')} value={[b?.bankName, b?.branch].filter(Boolean).join(', ') || '—'} />
      </Card>
      <Card style={st.listCard}>
        <CheckRow visit={visit} path={BANK_CHEQUE_PATH} label={t('bank.cheque')} value={t('documents.missing')} files={b?.cheque} check={asked.has(BANK_CHEQUE_PATH)} />
        <CheckRow visit={visit} path={BANK_ACCOUNT_PATH} label={t('bank.check')} value={t('bank.details')} check={asked.has(BANK_ACCOUNT_PATH)} last />
      </Card>
      <Card>
        <Text style={[z.title, { marginBottom: 6 }]}>{t('bank.match')}</Text>
        {(['matchName', 'matchAccount', 'matchIfsc'] as const).map(k => (
          <View key={k} style={[z.rowCenter, { paddingVertical: 4 }]}>
            <ZIcon name="check" size={14} color={C.success} strokeWidth={2.4} />
            <Text style={[z.body, { marginLeft: 8, flex: 1 }]}>{t(`bank.${k}`)}</Text>
          </View>
        ))}
      </Card>
      {wrong ? <Strip text={t('bank.wrongNote')} tone="warning" /> : null}
      <DarkButton title={t('bank.save')} ready={!problems.length} onPress={() => (problems.length ? ui.toast(problemText(t, problems[0]!), { long: true }) : visit.back())} testID="visit-bank-save" />
    </>
  );
}

// ------------------------------------------------------------------ 11. result

function Result({ visit }: { visit: Visit }) {
  const app = useSa();
  const ui = useUi();
  const { v, t, open } = visit;
  const [decision, setDecision] = useState<'recommend' | 'reject' | null>(v.result?.decision ?? null);
  const [reason, setReason] = useState(v.result?.reason ?? '');
  const [remarks, setRemarks] = useState(v.remarks);
  const sum = totals(v);
  const problems = decision ? resultProblems(v, decision, reason, remarks) : [];
  const save = async () => {
    if (!decision) return ui.toast(t('result.choose'));
    if (problems.length) return ui.toast(problemText(t, problems[0]!), { long: true });
    await app.schemes.setResult(v.detail, decision, decision === 'reject' ? reason.trim() : '', remarks.trim());
    visit.sync();
    visit.back();
  };
  return (
    <>
      <SectionLabel label={t('result.amounts')} />
      <AmountTable v={v} t={t} />
      <Card>
        <Line label={t('result.eligible')} value={money(t, eligibleOf(v))} testID="visit-eligible" />
        <Text style={[z.muted, { marginTop: 6 }]}>{t('decision.grade', { Share: v.detail.sharePercent ?? 0, Max: rupees(v.detail.maxAmount) })}</Text>
      </Card>
      <SectionLabel label={t('result.decision')} />
      <View style={{ flexDirection: 'row', gap: 10, marginBottom: 14 }}>
        {(['recommend', 'reject'] as const).map(x => (
          <DarkButton key={x} title={t(`decision.${x}`)} outline={decision !== x} icon={decision === x ? 'check' : undefined} onPress={() => (open ? setDecision(x) : undefined)} style={{ flex: 1 }} testID={`visit-decision-${x}`} />
        ))}
      </View>
      {decision === 'reject' ? <Field label={t('decision.reason')} value={reason} onChangeText={setReason} multiline maxLength={REMARK_MAX} editable={open} testID="visit-reject-reason" /> : null}
      <SectionLabel label={t('meeting.remarks')} right={<CharCounter used={remarks.length} limit={RESULT_REMARKS_MAX} />} />
      <Field value={remarks} onChangeText={setRemarks} multiline maxLength={RESULT_REMARKS_MAX} editable={open} placeholder={t('remarks.placeholder')} testID="visit-result-remarks" />
      <Text style={[z.muted, { marginBottom: 12 }]}>{t('result.note')}</Text>
      {problems.length ? <Missing problems={problems} t={t} testID="visit-result-missing" /> : null}
      <DarkButton title={t('result.save')} ready={!!decision && !problems.length} onPress={() => void save()} style={{ marginTop: 12 }} testID="visit-result-save" />
    </>
  );
}

function AmountTable({ v, t }: { v: TechVisitView; t: T }) {
  const sum = totals(v);
  const row = (key: string, a: string, b: string, c: string, style?: object, text?: object) => (
    <View key={key} style={[st.tr, style]}>
      <Text style={[st.td, { flex: 1.7 }, text]}>{a}</Text>
      <Text style={[st.td, st.num, text]}>{b}</Text>
      <Text style={[st.td, st.num, text]}>{c}</Text>
    </View>
  );
  return (
    <Card style={{ padding: 0, overflow: 'hidden' }} testID="visit-amounts">
      {row('head', t('result.item'), t('amount.claimed'), t('amount.verifiedShort'), st.th, st.thText)}
      {v.items.filter(i => i.hasClaim).map((i, n) => row(i.key, `${n + 1}. ${i.title}`, rupees(i.claimed), rupees(i.verified)))}
      {row('total', t('result.total'), rupees(sum.claimed), rupees(sum.verified), { borderBottomWidth: 0 }, { fontWeight: '700' })}
    </Card>
  );
}

// ------------------------------------------------------------------ 12. preview

function Preview({ visit }: { visit: Visit }) {
  const ui = useUi();
  const { v, t, thumbs } = visit;
  const head = (title: string, action: string, step: Step, testID: string) => (
    <View style={[z.rowBetween, { gap: 8, marginBottom: 6 }]}>
      <Text style={[z.title, { flex: 1 }]}>{title}</Text>
      <Pressable onPress={() => visit.go(step)} hitSlop={10} accessibilityRole="button" testID={testID}>
        <Text style={st.link}>{action}</Text>
      </Pressable>
    </View>
  );
  const state = (path: string) => (v.checks[path]?.status === VALID ? t('answers.valid') : v.checks[path]?.status === NOT_VALID ? `${t('answers.notValid')}: ${v.checks[path]?.remarks ?? ''}` : t('steps.pending'));
  const label = (value: string | null | undefined, ok: boolean | null) => (!value ? '—' : ok ? t('preview.same', { Value: value }) : value);
  const problems = v.result ? resultProblems(v, v.result.decision, v.result.reason, v.remarks) : [];
  const edit = visit.open ? t('preview.edit') : t('preview.view');
  return (
    <>
      <Text style={[z.sub, { marginBottom: 12 }]}>{t('preview.note')}</Text>
      <Card>
        {head(t('meeting.title'), t('preview.view'), { name: 'meeting' }, 'visit-preview-meeting')}
        <Line label={t('meeting.participants')} value={String(v.meeting?.participants.length ?? 0)} />
        <Line label={t('steps.site')} value={String((v.photos[SITE_PHOTOS_SLOT] ?? []).length)} />
        <Line label={t('attendance.in')} value={formatDateTime(v.startedOn)} />
        <Line label={t('attendance.out')} value={formatDateTime(v.endedOn)} />
      </Card>
      {v.items.map((i, n) => {
        const pictures = POINTS.map(p => (v.photos[pointSlot(i.section, i.index, p)] ?? []).at(-1)).filter((p): p is ShownPhoto => !!p);
        const answers = [...i.answers.details, ...i.answers.invoice, ...i.answers.documents].filter(a => a.checkOnsite);
        return (
          <Card key={i.key} testID={`visit-preview-${i.key}`}>
            {head(`${n + 1}. ${i.title}`, edit, { name: 'item', key: i.key }, `visit-preview-edit-${i.key}`)}
            {i.technology ? (
              <>
                <Line label={t('pictures.make')} value={label(i.entry.make, i.makeMatches)} />
                <Line label={t('pictures.model')} value={label(i.entry.model, i.modelMatches)} />
                <Line label={t('pictures.serial')} value={i.entry.serial || '—'} />
              </>
            ) : null}
            {answers.map(a => (
              <Line key={a.path} label={a.label} value={[a.files?.length ? null : a.value, state(a.path)].filter(Boolean).join(', ')} />
            ))}
            {i.hasClaim ? <Line label={t('amount.short')} value={i.verified === i.claimed ? t('preview.noChange', { Amount: rupees(i.claimed) }) : t('preview.changed', { From: rupees(i.claimed), To: rupees(i.verified) })} testID={`visit-preview-amount-${i.key}`} /> : null}
            {i.needsReason ? <Line label={t('amount.reason')} value={i.entry.reason ?? '—'} /> : null}
            {i.technology ? <Line label={t('tabs.pictures')} value={t('items.of', { Done: pictures.length, Total: POINTS.length })} /> : null}
            {pictures.some(p => p.photoId && thumbs[p.photoId]) ? (
              <View style={st.strip}>
                {pictures.map(p => (p.photoId && thumbs[p.photoId] ? <Image key={p.key} source={{ uri: base64Uri(thumbs[p.photoId]!) }} style={st.stripImage} resizeMode="cover" /> : null))}
              </View>
            ) : null}
          </Card>
        );
      })}
      {bankPlaces(v).length ? (
        <Card>
          {head(t('bank.title'), edit, { name: 'bank' }, 'visit-preview-bank')}
          {bankPlaces(v).map(p => (
            <Line key={p.path} label={p.path === BANK_CHEQUE_PATH ? t('bank.cheque') : t('bank.details')} value={state(p.path)} />
          ))}
        </Card>
      ) : null}
      <Card>
        {head(t('result.title'), edit, { name: 'result' }, 'visit-preview-result')}
        <Line label={t('result.decision')} value={v.result ? t(`decision.${v.result.decision}`) : '—'} />
        {v.result?.decision === 'reject' ? <Line label={t('decision.reason')} value={v.result.reason} /> : <Line label={t('result.totalVerified')} value={money(t, totals(v).verified)} />}
        <Line label={t('meeting.remarks')} value={v.remarks || '—'} />
      </Card>
      <Missing problems={problems} t={t} testID="visit-preview-missing" />
      {visit.open ? (
        <DarkButton
          title={t('preview.continue')}
          ready={!!v.result && !problems.length}
          onPress={() => (!v.result ? ui.toast(t('result.choose')) : problems.length ? ui.toast(problemText(t, problems[0]!), { long: true }) : visit.go({ name: 'final' }))}
          style={{ marginTop: 12 }}
          testID="visit-preview-continue"
        />
      ) : null}
    </>
  );
}

// ------------------------------------------------------------------ 13. final submission

function Final({ visit }: { visit: Visit }) {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const tApp = useT();
  const { v, t } = visit;
  const points = v.detail.submitChecklist ?? [];
  const [ticked, setTicked] = useState<string[]>([]);
  const done = points.filter(p => ticked.includes(p.id)).length;
  const left = checklistProblems(points, ticked);
  const submit = async () => {
    if (!v.result) return;
    if (!(await isNetworkAvailable())) return ui.showAlert(t('submit.offline'));
    ui.showLoading();
    let r: { ok: boolean; message: string };
    try {
      r = await app.schemes.submit(v.detail, { decision: v.result.decision, reason: v.result.reason || null, remarks: v.remarks.trim() || null, submitChecklist: points.map(p => p.id) });
    } catch (e) {
      ui.hideLoading();
      return ui.showAlert(isNetworkError(e) ? t('submit.offline') : t('visit.notAvailable'));
    }
    ui.hideLoading();
    if (r.ok) ui.alert(null, r.message, [{ text: tApp('common.ok'), onPress: () => nav.pop() }], false);
    else ui.showAlert(r.message);
  };
  const confirm = () => {
    if (left.length) return ui.toast(problemText(t, left[0]!), { long: true });
    const recommend = v.result?.decision === 'recommend';
    ui.alert(
      recommend ? t('confirm.recommendTitle') : t('confirm.rejectTitle'),
      recommend ? t('confirm.recommendText', { Claim: rupees(totals(v).verified), Amount: rupees(eligibleOf(v)) }) : t('confirm.rejectText'),
      [
        { text: t('confirm.cancel'), style: 'cancel' },
        { text: t('confirm.submit'), style: recommend ? 'default' : 'destructive', onPress: () => void submit() },
      ],
    );
  };
  return (
    <>
      <Strip text={t('final.ready')} tone="success" icon="check" />
      {points.length ? (
        <>
          <SectionLabel label={t('final.tick')} right={<Text style={z.sub} testID="visit-ticks">{t('items.of', { Done: done, Total: points.length })}</Text>} />
          <Card style={st.listCard}>
            {points.map((p, i) => {
              const on = ticked.includes(p.id);
              return (
                <Pressable key={p.id} style={[st.step, i === points.length - 1 ? { borderBottomWidth: 0 } : null]} onPress={() => setTicked(now => (on ? now.filter(x => x !== p.id) : [...now, p.id]))} accessibilityRole="checkbox" accessibilityState={{ checked: on }} testID={`visit-tick-${p.id}`}>
                  <View style={[st.box, on ? st.boxOn : null]}>{on ? <ZIcon name="check" size={14} color={C.tInverse} strokeWidth={2.6} /> : null}</View>
                  <Text style={[z.body, { flex: 1 }]}>{p.text}</Text>
                </Pressable>
              );
            })}
          </Card>
        </>
      ) : null}
      <DarkButton title={points.length > done ? t('final.submitLeft', { Count: points.length - done }) : t('final.submit')} ready={!left.length} onPress={confirm} testID="visit-final-submit" />
    </>
  );
}

const TEAL = '#00727A';

const st = StyleSheet.create({
  line: { flexDirection: 'row', justifyContent: 'space-between', paddingVertical: 4, gap: 12 },
  lineLabel: { fontSize: 13, color: C.tMuted, flexShrink: 1, maxWidth: '50%' },
  lineValue: { fontSize: 13, fontWeight: '700', color: C.tPrimary, flex: 1, textAlign: 'right' },
  missing: { backgroundColor: C.warningBg, borderRadius: 12, padding: 12, marginTop: 4 },
  missingHead: { fontSize: 12, fontWeight: '700', color: C.warningText, marginBottom: 4 },
  missingLine: { fontSize: 13, color: C.tPrimary, marginTop: 2 },
  listCard: { paddingVertical: 2 },
  row: { borderBottomColor: C.divider, borderBottomWidth: 1, paddingVertical: 11 },
  rowLine: { flexDirection: 'row', flexWrap: 'wrap', alignItems: 'center', gap: 8 },
  rowText: { flexGrow: 1, flexShrink: 1, flexBasis: 130 },
  rowLabel: { fontSize: 12, color: C.tMuted, marginBottom: 2 },
  rowValue: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  file: { flexDirection: 'row', alignItems: 'center', paddingVertical: 5 },
  fileText: { marginLeft: 6, color: C.infoText, fontWeight: '700', fontSize: 13, flexShrink: 1 },
  choices: { flexDirection: 'row', gap: 6 },
  choice: { borderWidth: 1, borderColor: C.tDisabled, borderRadius: 8, minHeight: 36, paddingHorizontal: 11, alignItems: 'center', justifyContent: 'center', backgroundColor: C.surface },
  choiceText: { fontSize: 13, fontWeight: '700', color: C.tPrimary },
  grid: { flexDirection: 'row', flexWrap: 'wrap', gap: 10, marginBottom: 12 },
  tileBox: { width: '31%' },
  tile: { width: '100%', aspectRatio: 1.3, borderRadius: 10, overflow: 'hidden', backgroundColor: C.divider, alignItems: 'center', justifyContent: 'center' },
  tileEmpty: { backgroundColor: C.primaryBg, borderWidth: 1.5, borderStyle: 'dashed', borderColor: C.primaryDark },
  tileNote: { fontSize: 11, color: C.tMuted, textAlign: 'center', marginTop: 2 },
  tileLabel: { fontSize: 12, color: C.tPrimary, marginTop: 4, lineHeight: 16 },
  tick: { position: 'absolute', top: 5, right: 5, width: 20, height: 20, borderRadius: 10, backgroundColor: C.success, alignItems: 'center', justifyContent: 'center' },
  link: { color: C.infoText, fontSize: 13, fontWeight: '700', paddingVertical: 2 },
  addLink: { color: C.primaryText, fontSize: 13, fontWeight: '800' },
  step: { flexDirection: 'row', alignItems: 'center', paddingVertical: 11, borderBottomColor: C.divider, borderBottomWidth: 1 },
  stepIcon: { width: 36, height: 36, borderRadius: 9, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', marginRight: 12 },
  stepTitle: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  initials: { width: 36, height: 36, borderRadius: 18, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', marginRight: 12 },
  initialsText: { fontSize: 13, fontWeight: '800', color: C.primaryText },
  two: { flexDirection: 'row', gap: 12, marginVertical: 12 },
  selfie: { flex: 1, alignItems: 'center' },
  selfieRound: { width: 104, height: 104, borderRadius: 52, overflow: 'hidden', backgroundColor: C.muted, alignItems: 'center', justifyContent: 'center' },
  selfieImage: { width: 104, height: 104 },
  selfieLabel: { fontSize: 13, color: C.tSecondary, marginTop: 6, textAlign: 'center' },
  groupPhoto: { width: '100%', height: 180, borderRadius: 10, marginBottom: 8 },
  tabs: { flexDirection: 'row', backgroundColor: C.divider, borderRadius: 10, padding: 3, marginBottom: 14 },
  tab: { flex: 1, borderRadius: 8, minHeight: 44, paddingHorizontal: 4, alignItems: 'center', justifyContent: 'center' },
  tabOn: { backgroundColor: C.surface },
  tabText: { fontSize: 13, color: C.tSecondary, textAlign: 'center' },
  tr: { flexDirection: 'row', borderBottomColor: C.divider, borderBottomWidth: 1, paddingHorizontal: 12, paddingVertical: 9, gap: 8 },
  td: { flex: 1, fontSize: 13, color: C.tPrimary },
  num: { textAlign: 'right' },
  th: { backgroundColor: TEAL, borderBottomWidth: 0 },
  thText: { color: C.tInverse, fontWeight: '700' },
  strip: { flexDirection: 'row', gap: 4, marginTop: 8 },
  stripImage: { flex: 1, maxWidth: 46, height: 34, borderRadius: 4 },
  box: { width: 22, height: 22, borderRadius: 6, borderWidth: 2, borderColor: C.tMuted, alignItems: 'center', justifyContent: 'center', marginRight: 12 },
  boxOn: { backgroundColor: C.success, borderColor: C.success },
});
