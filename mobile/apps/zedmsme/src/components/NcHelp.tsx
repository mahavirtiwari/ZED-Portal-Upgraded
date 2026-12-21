import React, { useEffect, useState } from 'react';
import { StyleSheet, Text, View } from 'react-native';
import { colors, dimens, htmlToPlain, isNetworkAvailable, useAppText, useUi, ZedButton, zedDevice, type Ui } from '@zed/shared';
import type { NcHelpCheckpoint, NcHelpRequirement, NcHelpTemplate, NcHelpVideo } from '../api';
import type { MsmeApp } from '../app/MsmeApp';
import type { CertificationType } from '../models';
import { isSignInRefused, plainText, withRenewedSignIn } from './documents';

/**
 * 2026-12-04 (approved by the product owner): the help on an NC requirement's screen of the ZED MSME app, as the web's NC section
 * shows it (portal Msme/AppNcHelp): the requirement's video at the top (full screen inside the app: no download, share or link
 * out) and, for each checkpoint the assessor answered No or Partial, the remark, what to do and the suggested templates (tap:
 * downloaded to the phone and opened). Only what the Admin entered; the NC reply and its submit are unchanged.
 */

const YOUTUBE_EMBED = /^https:\/\/www\.youtube-nocookie\.com\/embed\/[A-Za-z0-9_-]{11}$/;
const HTTPS = /^https:\/\/[^\s"'<>\\]+$/i;
const YOUTUBE_ID = /^[A-Za-z0-9_-]{11}$/;
const VIDEO_FILE = /\.(mp4|webm|ogg|ogv|m4v|mov)$/i;

/** The video when it can be played inside the app (the server's kinds, checked again); else null (no button). */
export function playableVideo(v: NcHelpVideo | null | undefined): NcHelpVideo | null {
  if (!v || typeof v.src !== 'string') return null;
  if (v.kind === 'youtube') return YOUTUBE_EMBED.test(v.src) ? v : null;
  return (v.kind === 'file' || v.kind === 'page') && HTTPS.test(v.src) ? v : null;
}

/**
 * The requirement's own video address (GetNcDetailsByType's videoUrl) as the server would play it, for when the help could not
 * be loaded: YouTube as youtube-nocookie.com's embed, a video file, or another https page (MsmeNcHelp.VideoOf).
 */
export function videoOf(url: string | null | undefined): NcHelpVideo | null {
  // Parsed by hand: React Native's URL has no reliable host / path / query getters.
  const raw = (url ?? '').trim();
  const m = /^(https?):\/\/([^/?#\s]+)([^?#\s]*)(\?[^#\s]*)?/i.exec(raw);
  if (!m || m[2]!.includes('@')) return null;
  const https = m[1]!.toLowerCase() === 'https';
  const host = m[2]!.split(':')[0]!.toLowerCase().replace(/^www\./, '').replace(/^m\./, '');
  const path = m[3] ?? '';
  const parts = path.split('/').filter(Boolean);
  let id: string | null = null;
  if (host === 'youtu.be') id = parts[0] ?? null;
  else if (host === 'youtube.com' || host === 'youtube-nocookie.com' || host === 'music.youtube.com') {
    if (parts.length >= 2 && ['embed', 'shorts', 'live', 'v'].includes(parts[0]!)) id = parts[1]!;
    else if (parts.length === 1 && parts[0] === 'watch') id = /[?&]v=([^&#]+)/.exec(m[4] ?? '')?.[1] ?? null;
  }
  if (id && YOUTUBE_ID.test(id)) return { kind: 'youtube', src: `https://www.youtube-nocookie.com/embed/${id}` };
  if (!https || !HTTPS.test(raw)) return null;
  return { kind: VIDEO_FILE.test(path) ? 'file' : 'page', src: raw };
}

/**
 * 2026-12-21: the open NC's help on every requirement (asked from the portal once per screen); null offline, without help or until
 * it arrives. The NC list uses it to find a requirement's raised checkpoints when the NC details on the phone do not say.
 */
export function useNcHelpAll(app: MsmeApp, type: CertificationType, surveillance: boolean, enabled = true) {
  const [help, setHelp] = useState<NcHelpRequirement[] | null>(null);
  useEffect(() => {
    let live = true;
    if (!enabled) return;
    (async () => {
      try {
        if (!(await isNetworkAvailable())) return;
        const r = await withRenewedSignIn(app, () => app.api.getNcHelp(type, surveillance));
        if (live) setHelp(r?.status === '1' ? (r.help?.requirements ?? []) : null);
      } catch {
        // The help is an extra: the NC screens work without it.
      }
    })();
    return () => {
      live = false;
    };
  }, [app, type, surveillance, enabled]);
  return help;
}

/** The help of one requirement among all of them (parameter and requirement codes, trimmed). */
export function helpOf(all: NcHelpRequirement[] | null | undefined, sectionCode: string | null | undefined, requirementCode: string | null | undefined) {
  if (!all || !sectionCode || !requirementCode) return null;
  return all.find(h => String(h.sectionCode).trim() === String(sectionCode).trim() && String(h.requirementCode).trim() === String(requirementCode).trim()) ?? null;
}

/**
 * The open NC's help on one requirement (asked from the portal once per screen); null offline or without help. 2026-12-15: Bronze too
 * (a Bronze Desktop + Onsite case has NC rounds; the checkpoints were missing on its NC screen).
 */
export function useNcHelp(app: MsmeApp, type: CertificationType, surveillance: boolean, sectionCode: string | null | undefined, requirementCode: string | null | undefined) {
  const all = useNcHelpAll(app, type, surveillance, !!sectionCode && !!requirementCode);
  return helpOf(all, sectionCode, requirementCode);
}

/** Plays the requirement video full screen inside the app (ZedVideoActivity of @zed/shared). */
export async function playRequirementVideo(app: MsmeApp, ui: Ui, video: NcHelpVideo, title: string) {
  const v = playableVideo(video);
  if (!v) return;
  if (!(await isNetworkAvailable())) return ui.toast(plainText(app, 'app.msme.nc.help.videoOffline'), { long: true });
  const device = zedDevice() as { playVideo?: (kind: string, src: string, title: string) => void };
  if (typeof device.playVideo !== 'function') return ui.showAlert(plainText(app, 'app.msme.nc.help.updateApp'));
  device.playVideo(v.kind, v.src, title);
}

const MIME: Record<string, string> = {
  docx: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document',
  xlsx: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
};

/** Downloads a suggested template with the sign-in token (portal Msme/AppNcSample) and opens it. */
export async function downloadTemplate(app: MsmeApp, ui: Ui, type: CertificationType, surveillance: boolean, template: NcHelpTemplate) {
  if (!(await isNetworkAvailable())) return ui.toast(plainText(app, 'app.msme.nc.help.downloadOffline'), { long: true });
  const extension = (template.fileType || '').toLowerCase();
  const fileName = template.fileName || `Template.${extension || 'pdf'}`;
  ui.showLoading();
  try {
    const local = await withRenewedSignIn(app, () =>
      zedDevice().downloadFile(app.api.ncSampleUrl(type, surveillance, template.id), fileName, app.session.appToken),
    );
    const device = zedDevice() as { openFile?: (path: string, fileName: string, mimeType: string) => void };
    if (extension === 'pdf') zedDevice().openPdf(local, fileName);
    else if (extension === 'jpg' || extension === 'jpeg' || extension === 'png') zedDevice().openImage(local);
    else if (typeof device.openFile === 'function') device.openFile(local, fileName, MIME[extension] ?? 'application/octet-stream');
    else ui.toast(plainText(app, 'app.msme.nc.help.openFailed'), { long: true });
  } catch (e) {
    if (isSignInRefused(e)) ui.showAlert(plainText(app, 'app.msme.documents.signInAgain'));
    else ui.toast(plainText(app, 'app.msme.nc.help.downloadFailed'), { long: true });
  } finally {
    ui.hideLoading();
  }
}

/** An Admin text as plain text, re-rendered when the server's arrive. */
export function usePlain(key: string, fields?: Record<string, string | number | null | undefined>): string {
  const t = useAppText(key, fields);
  return t ? htmlToPlain(t.html).trim() : '';
}

/**
 * The top of the NC requirement screen: what the requirement is for and its video. `hideName`: 2026-12-20, the requirement card
 * above already shows the requirement's name.
 */
export function NcHelpHeader({ help, video, onPlay, hideName }: { help: NcHelpRequirement | null; video: NcHelpVideo | null; onPlay: () => void; hideName?: boolean }) {
  const heading = usePlain('app.msme.nc.help.heading');
  const purposeLabel = usePlain('app.msme.nc.help.purposeLabel');
  const videoButton = usePlain('app.msme.nc.help.videoButton');
  const purpose = help?.purpose?.trim();
  if (!purpose && !video) return null;
  return (
    <View style={styles.header} testID="nc-help-header">
      <Text style={styles.kicker}>{heading}</Text>
      {help?.requirementName && !hideName ? <Text style={styles.name}>{help.requirementName}</Text> : null}
      {purpose ? (
        <Text style={styles.purpose}>
          <Text style={styles.bold}>{`${purposeLabel}: `}</Text>
          {purpose}
        </Text>
      ) : null}
      {video ? <ZedButton title={`▶  ${videoButton}`} allCaps={false} onPress={onPlay} style={styles.videoButton} testID="nc-help-video" /> : null}
    </View>
  );
}

/** The checkpoints the assessor answered No or Partial, each with its remark, what to do and the suggested templates. */
export function NcHelpCheckpoints({ help, onDownload }: { help: NcHelpRequirement | null; onDownload: (t: NcHelpTemplate) => void }) {
  if (!help || help.checkpoints.length === 0) return null;
  return (
    <View style={styles.list} testID="nc-help-checkpoints">
      {help.checkpoints.map(c => (
        <CheckpointHelp key={c.optionCode} checkpoint={c} onDownload={onDownload} />
      ))}
    </View>
  );
}

function CheckpointHelp({ checkpoint: c, onDownload }: { checkpoint: NcHelpCheckpoint; onDownload: (t: NcHelpTemplate) => void }) {
  const no = usePlain('app.msme.nc.help.answerNo');
  const partial = usePlain('app.msme.nc.help.answerPartial');
  const remarkLabel = usePlain('app.msme.nc.help.remarkLabel');
  const whatToDo = usePlain('app.msme.nc.help.whatToDoLabel');
  const one = usePlain('app.msme.nc.help.templateLabel');
  const several = usePlain('app.msme.nc.help.templatesLabel');
  const download = usePlain('app.msme.nc.help.downloadButton');
  const isPartial = c.answer === 'Partial';
  return (
    <View style={styles.card} testID={`nc-help-checkpoint-${c.optionCode}`}>
      <View style={styles.cardTop}>
        <Text style={[styles.chip, isPartial ? styles.chipPartial : styles.chipNo]}>{isPartial ? partial : no}</Text>
        <Text style={styles.cpText}>{c.text}</Text>
      </View>
      {c.remarks ? (
        <View style={styles.part}>
          <Text style={styles.label}>{remarkLabel}</Text>
          <Text style={styles.body}>{c.remarks}</Text>
        </View>
      ) : null}
      {c.whatToDo.length > 0 ? (
        <View style={styles.part}>
          <Text style={styles.label}>{whatToDo}</Text>
          {c.whatToDo.map((a, i) => (
            <Text key={i} style={styles.body}>{`•  ${a}`}</Text>
          ))}
        </View>
      ) : null}
      {c.templates.length > 0 ? (
        <View style={styles.part}>
          <Text style={styles.label}>{c.templates.length === 1 ? one : several}</Text>
          {c.templates.map(t => (
            <View key={t.id} style={styles.file}>
              <Text style={styles.fileTag}>{(t.fileType || 'file').toUpperCase()}</Text>
              <Text style={styles.fileName}>{t.name}</Text>
              <ZedButton title={download} allCaps={false} onPress={() => onDownload(t)} style={styles.download} textStyle={styles.downloadText} testID={`nc-help-template-${t.id}`} />
            </View>
          ))}
        </View>
      ) : null}
    </View>
  );
}

/** The NC requirement screen's help: the header (top) and the checkpoints (above the reply), with their actions wired. */
export function useNcHelpActions(app: MsmeApp, type: CertificationType, surveillance: boolean, title: string, help: NcHelpRequirement | null, fallbackVideoUrl?: string | null) {
  const ui = useUi();
  const video = playableVideo(help?.video) ?? (help ? null : videoOf(fallbackVideoUrl));
  return {
    video,
    play: () => (video ? playRequirementVideo(app, ui, video, title) : undefined),
    download: (t: NcHelpTemplate) => downloadTemplate(app, ui, type, surveillance, t),
  };
}

const styles = StyleSheet.create({
  header: { backgroundColor: '#E3F2F3', borderRadius: 8, borderWidth: 1, borderColor: '#CFE5E7', padding: dimens.padding3, marginVertical: dimens.padding2 },
  kicker: { fontSize: 12, fontWeight: 'bold', color: colors.appColorDark, letterSpacing: 0.4 },
  name: { fontSize: 15, fontWeight: 'bold', color: '#123B3E', marginTop: 2 },
  purpose: { fontSize: dimens.textSize14, color: colors.textColor, marginTop: 4 },
  bold: { fontWeight: 'bold' },
  videoButton: { alignSelf: 'flex-start', marginTop: dimens.padding2 },
  list: { marginVertical: dimens.padding2 },
  card: { borderWidth: 1, borderColor: '#DCEBEC', borderRadius: 8, padding: dimens.padding3, marginBottom: dimens.padding2, backgroundColor: colors.white },
  cardTop: { flexDirection: 'row', alignItems: 'flex-start' },
  chip: { fontSize: 12, fontWeight: 'bold', borderRadius: 10, paddingHorizontal: 9, paddingVertical: 1, marginRight: dimens.padding2, overflow: 'hidden' },
  chipNo: { backgroundColor: '#FDECEA', color: '#A3261B' },
  chipPartial: { backgroundColor: '#FFF3DC', color: '#8A5200' },
  cpText: { flex: 1, fontSize: dimens.textSize14, fontWeight: 'bold', color: colors.textColor },
  part: { marginTop: dimens.padding2 },
  label: { fontSize: 12, fontWeight: 'bold', color: colors.appColorDark, marginBottom: 2 },
  body: { fontSize: dimens.textSize14, color: colors.textColor },
  file: { flexDirection: 'row', flexWrap: 'wrap', alignItems: 'center', borderWidth: 1, borderColor: '#DCEBEC', borderRadius: 6, padding: dimens.padding1, marginTop: 4, backgroundColor: '#F8FCFC' },
  fileTag: { fontSize: 11, fontWeight: 'bold', color: '#174A4E', backgroundColor: '#D9EEF0', borderRadius: 4, paddingHorizontal: 6, paddingVertical: 1, marginRight: dimens.padding2, overflow: 'hidden' },
  fileName: { flex: 1, minWidth: 120, fontSize: dimens.textSize14, color: colors.textColor },
  download: { alignSelf: 'center', marginLeft: dimens.padding2, paddingVertical: 4, paddingHorizontal: 12, minHeight: 0 },
  downloadText: { fontSize: 13 },
});
