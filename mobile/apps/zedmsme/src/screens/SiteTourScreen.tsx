import React, { useCallback, useEffect, useRef, useState } from 'react';
import { Image, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import {
  colors,
  fileUri,
  htmlToPlain,
  isNetworkAvailable,
  isSuccess,
  RealTries,
  removePhoto,
  ScreenFrame,
  UNKNOWN_ERROR,
  useNavigation,
  useRoute,
  useUi,
  viewPhoto,
  type PhotoData,
} from '@zed/shared';
import type { RemoteSiteTourResponse } from '../api';
import type { MsmeApp } from '../app/MsmeApp';
import { useMsme } from '../app/context';
import { useScreenCapture } from '../components/capture';
import { levelDisplayName } from '../levels';
import { type CertificationType, type RemoteTourData } from '../models';

/** The pictures of a section shown before "+n". */
const THUMBS_SHOWN = 4;
/** "Other pictures": pictures without a section. */
const OTHER = '';

const tourKey = (type: CertificationType, surveillance: boolean) => `${surveillance ? 'surveillance' : 'certification'}:${type}`;

/** The tour this phone keeps for the level: the last known sections and the pictures not sent yet. */
export function keptTour(app: MsmeApp, type: CertificationType, surveillance: boolean): RemoteTourData {
  const kept = app.user?.remoteTours?.[tourKey(type, surveillance)];
  return { open: kept?.open ?? false, sections: kept?.sections ?? [], otherCount: kept?.otherCount ?? 0, otherMax: kept?.otherMax ?? 0, pictures: kept?.pictures ?? [] };
}

function keepTour(app: MsmeApp, type: CertificationType, surveillance: boolean, tour: RemoteTourData) {
  if (!app.user) return Promise.resolve();
  app.user.remoteTours = { ...(app.user.remoteTours ?? {}), [tourKey(type, surveillance)]: tour };
  return app.persist();
}

/** Asks the server for the site tour; without an answer the kept one stays. */
async function askTour(app: MsmeApp, type: CertificationType, surveillance: boolean): Promise<RemoteTourData> {
  if (app.loginId && (await isNetworkAvailable())) {
    const r: RemoteSiteTourResponse | null = await app.api.getRemoteSiteTour(app.loginId, type, surveillance).catch(() => null);
    if (r && isSuccess(r)) {
      const kept = keptTour(app, type, surveillance);
      await keepTour(app, type, surveillance, {
        open: r.open === true,
        // Closed: the sections are not sent; the last known ones name the pictures still on this phone.
        sections: r.open ? (r.sections ?? []) : kept.sections,
        otherCount: r.otherCount ?? 0,
        otherMax: r.otherMax ?? 0,
        pictures: kept.pictures,
      });
    }
  }
  return keptTour(app, type, surveillance);
}

/** Whether the level's site tour can be opened: the server takes pictures now, or this phone still has some to send. */
export function useSiteTourOffered(type: CertificationType, surveillance: boolean, ask: boolean): boolean {
  const app = useMsme();
  const [, rerender] = useState(0);
  useEffect(() => {
    if (!ask) return undefined;
    let alive = true;
    askTour(app, type, surveillance)
      .then(() => alive && rerender(x => x + 1))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [app, type, surveillance, ask]);
  const tour = keptTour(app, type, surveillance);
  return ask && (tour.open || tour.pictures.length > 0);
}

/**
 * 2026-12-30 (the user on rule 59): the unit's site tour of a remote assessment, for certification and surveillance: pictures
 * under the Admin's site tour sections, as the assessor asks for them in the meeting, and under "Other pictures". They stay on
 * the phone until "Send pictures to the assessor"; a sent one leaves the phone and is only counted.
 */
export function SiteTourScreen() {
  const app = useMsme();
  const nav = useNavigation();
  const ui = useUi();
  const { certificationType: type, isSurveillance = false } = useRoute<{ certificationType: CertificationType; isSurveillance?: boolean }>().params;
  const capturer = useScreenCapture('toast');
  const [tour, setTour] = useState<RemoteTourData>(() => keptTour(app, type, isSurveillance));
  const [expanded, setExpanded] = useState<string[]>([]);
  const busy = useRef(false);
  const tries = useRef(new RealTries());
  const text = (key: string, fields?: Record<string, string | number>) => {
    const t = app.texts.get(`app.msme.siteTour.${key}`, fields);
    return t ? htmlToPlain(t.html) : '';
  };

  const realText = (key: string) => {
    const t = app.texts.get(`app.msme.${key}`);
    return t ? htmlToPlain(t.html) : '';
  };

  const refresh = useCallback(async () => setTour(await askTour(app, type, isSurveillance)), [app, type, isSurveillance]);
  useEffect(() => {
    refresh().catch(() => undefined);
  }, [refresh]);

  /** Changes the pictures kept on the phone, always from the newest kept ones. */
  const change = async (fn: (pictures: RemoteTourData['pictures']) => RemoteTourData['pictures']) => {
    const kept = keptTour(app, type, isSurveillance);
    const next = { ...kept, pictures: fn(kept.pictures) };
    setTour(next);
    await keepTour(app, type, isSurveillance, next);
  };

  /** One thing at a time: a second tap while the camera or the sending is open does nothing. */
  const once = async (work: () => Promise<void>) => {
    if (busy.current) return;
    busy.current = true;
    try {
      await work();
    } finally {
      busy.current = false;
    }
  };

  const take = (section: string) =>
    once(async () => {
      // 2026-12-30 (the user: "Screen pictures should be blocked completely"): as the assessor's site tour, in every
      // section and under "Other pictures"; a register or a notice is taken with the things around it.
      const photo = await capturer.capture('camera', { real: { mode: true, tries: tries.current, t: realText } });
      if (photo) await change(list => [...list, { section, photo }]);
    });

  /** A picture not sent yet: seen large, or removed. */
  const open = async (photo: PhotoData) => {
    const view = text('view');
    const remove = text('remove');
    const cancel = text('cancel');
    const i = await ui.pickItem(text('picture'), [view, remove, cancel], { cancelIndex: 2 });
    if (i === 0) viewPhoto(photo);
    if (i === 1)
      await once(async () => {
        await change(list => list.filter(p => p.photo.photoId !== photo.photoId));
        await removePhoto(app.photos, photo);
      });
  };

  const send = () =>
    once(async () => {
      const loginId = app.loginId;
      if (!loginId) return;
      if (!tour.pictures.length) return ui.showAlert(text('nothing'));
      if (!(await isNetworkAvailable())) return ui.showAlert(text('offline'));
      let sent = 0;
      let problem: string | null = null;
      ui.showLoading();
      try {
        for (const { section, photo } of [...tour.pictures]) {
          const data = (await app.photos.get(photo.photoId))?.photo ?? null;
          const r = await app.api
            .submitRemoteSiteTourPhoto(loginId, type, isSurveillance, section || null, { ...photo, photo: data })
            .catch((e: unknown) => ({ status: '0', errorMessage: e instanceof Error ? e.message : null }));
          if (!isSuccess(r)) {
            // The rest stays on the phone, to send again.
            problem = r.errorMessage?.trim() || UNKNOWN_ERROR;
            break;
          }
          sent += 1;
          await change(list => list.filter(p => p.photo.photoId !== photo.photoId));
          await removePhoto(app.photos, photo);
        }
        await refresh();
      } finally {
        ui.hideLoading();
      }
      if (problem) ui.showAlert(sent ? `${text('sentSome', { Count: sent })} ${problem}`.trim() : problem);
      else ui.toast(text('sent', { Count: sent }), { long: true });
    });

  const cards = [
    ...tour.sections.map((s, i) => ({ ...s, number: String(i + 1) })),
    { id: OTHER, title: text('other'), hint: text('otherHint'), min: 0, max: tour.otherMax, count: tour.otherCount, number: '+' },
  ];
  const known = new Set(tour.sections.map(s => s.id));
  // A section the Admin removed meanwhile: its pictures are shown, and sent, under "Other pictures".
  const keptOf = (id: string) => tour.pictures.filter(p => (known.has(p.section) ? p.section : OTHER) === id);
  const name = levelDisplayName(type, app.levels, app.user?.MsmeDetails?.msmeStatus);

  return (
    <ScreenFrame title={text('title')} backBar={{ zedId: app.user?.MsmeDetails?.ZedId, onBack: () => nav.pop() }} testID="site-tour">
      <ScrollView contentContainerStyle={styles.page}>
        <Text style={styles.sub}>{text(isSurveillance ? 'subSurveillance' : 'sub', { Level: name })}</Text>
        <View style={styles.note}>
          <Text style={styles.noteText} testID="site-tour-note">
            {tour.open ? text('note') : text('closed')}
          </Text>
        </View>
        {cards.map(c => {
          const kept = keptOf(c.id);
          const count = c.count + kept.length;
          const missing = count < c.min;
          const tone = c.id === OTHER ? styles.toneOther : missing ? styles.toneNeeded : styles.toneDone;
          const all = expanded.includes(c.id);
          const shown = all ? kept : kept.slice(0, THUMBS_SHOWN);
          const more = kept.length - shown.length;
          return (
            <View key={c.id || 'other'} style={[styles.card, c.id === OTHER && styles.cardOther]} testID={`site-tour-section-${c.id || 'other'}`}>
              <View style={[styles.number, { backgroundColor: tone.backgroundColor }]}>
                <Text style={[styles.numberText, { color: tone.color }]}>{c.number}</Text>
              </View>
              <View style={styles.body}>
                <View style={styles.head}>
                  <Text style={styles.title}>{c.title}</Text>
                  <Text style={[styles.chip, tone]} testID={`site-tour-chip-${c.id || 'other'}`}>
                    {missing ? text('needed', { Count: count, Min: c.min }) : text('added', { Count: count })}
                  </Text>
                </View>
                {c.hint ? <Text style={styles.hint}>{c.hint}</Text> : null}
                <View style={styles.thumbs}>
                  {c.count > 0 ? (
                    <View style={[styles.thumb, styles.more]} testID={`site-tour-sent-${c.id || 'other'}`}>
                      <Text style={styles.sentText}>{text('sentTile', { Count: c.count })}</Text>
                    </View>
                  ) : null}
                  {shown.map(({ photo }) => (
                    <Pressable key={photo.photoId} style={styles.thumb} onPress={() => open(photo)} testID={`site-tour-photo-${photo.photoId}`}>
                      <Image source={{ uri: fileUri(photo.photoPath ?? '') }} style={StyleSheet.absoluteFill} resizeMode="cover" />
                    </Pressable>
                  ))}
                  {more > 0 ? (
                    <Pressable style={[styles.thumb, styles.more]} onPress={() => setExpanded(e => [...e, c.id])} testID={`site-tour-more-${c.id || 'other'}`}>
                      <Text style={styles.moreText}>{`+${more}`}</Text>
                    </Pressable>
                  ) : null}
                  {tour.open && count < c.max ? (
                    <Pressable
                      style={[styles.thumb, styles.add]}
                      onPress={() => take(c.id)}
                      accessibilityRole="button"
                      accessibilityLabel={`${text('add')}: ${c.title}`}
                      testID={`site-tour-add-${c.id || 'other'}`}>
                      <Text style={styles.addText}>+</Text>
                    </Pressable>
                  ) : null}
                </View>
              </View>
            </View>
          );
        })}
        {tour.open ? (
          <Pressable style={({ pressed }) => [styles.send, pressed && styles.pressed]} onPress={send} accessibilityRole="button" testID="site-tour-send">
            <Text style={styles.sendText}>{text('send')}</Text>
          </Pressable>
        ) : null}
      </ScrollView>
    </ScreenFrame>
  );
}

const styles = StyleSheet.create({
  page: { padding: 12, paddingBottom: 28, gap: 10, backgroundColor: '#F1F5F5', flexGrow: 1 },
  sub: { color: '#4A5F64', fontSize: 14 },
  note: { backgroundColor: '#E2F0EF', borderRadius: 10, padding: 12 },
  noteText: { color: '#1F3A3E', fontSize: 14, lineHeight: 20 },
  card: { flexDirection: 'row', gap: 10, backgroundColor: colors.white, borderWidth: 1, borderColor: '#DBE5E6', borderRadius: 14, padding: 12 },
  cardOther: { borderStyle: 'dashed' },
  number: { width: 28, height: 28, borderRadius: 14, alignItems: 'center', justifyContent: 'center' },
  numberText: { fontSize: 14, fontWeight: '700' },
  body: { flex: 1 },
  head: { flexDirection: 'row', flexWrap: 'wrap', alignItems: 'flex-start', columnGap: 8, rowGap: 4 },
  title: { flexGrow: 1, flexShrink: 1, flexBasis: 120, color: '#14282C', fontSize: 15, fontWeight: '700' },
  hint: { color: '#546A70', fontSize: 13, marginTop: 3 },
  chip: { borderRadius: 11, overflow: 'hidden', paddingHorizontal: 9, paddingVertical: 3, fontSize: 12.5, fontWeight: '600' },
  toneDone: { backgroundColor: '#DDF3E4', color: '#17603A' },
  toneNeeded: { backgroundColor: '#FDEBCF', color: '#7A4A05' },
  toneOther: { backgroundColor: '#E9EEF0', color: '#465A60' },
  thumbs: { flexDirection: 'row', flexWrap: 'wrap', gap: 7, marginTop: 9 },
  thumb: { width: 52, height: 52, borderRadius: 8, overflow: 'hidden', backgroundColor: '#E3EBEB' },
  more: { alignItems: 'center', justifyContent: 'center' },
  moreText: { color: '#1F4E54', fontSize: 14, fontWeight: '700' },
  sentText: { color: '#1F4E54', fontSize: 12, fontWeight: '700', textAlign: 'center' },
  add: { alignItems: 'center', justifyContent: 'center', backgroundColor: colors.white, borderWidth: 1, borderStyle: 'dashed', borderColor: '#24666B' },
  addText: { color: '#24666B', fontSize: 20, lineHeight: 24 },
  send: { backgroundColor: '#1F4E54', borderRadius: 10, paddingVertical: 14, paddingHorizontal: 12, alignItems: 'center' },
  pressed: { opacity: 0.85 },
  sendText: { color: colors.white, fontSize: 15, fontWeight: '700', textAlign: 'center' },
});
