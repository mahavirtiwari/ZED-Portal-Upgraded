import React, { useCallback, useEffect, useState } from 'react';
import { RefreshControl, StyleSheet, Text, View } from 'react-native';
import { isNetworkAvailable, removePhoto, useNavigation, useUi, type FormField, type PhotoData } from '@zed/shared';
import { useSa } from '../app/context';
import type { FormCorrection } from '../api';
import { useT } from '../content/texts';
import { Badge, C, Card, EmptyState, HeroHeader, Page, useBottomInset, z, ZButton, ZScroll } from '../ui/zed';
import { FormFieldControl } from './BasicInfoScreens';
import { useSaPhotoCapture } from '../photo/capture';

/** The field of a correction, as the Basic Information form draws it (the Admin's own field: type, choices, help). */
export const fieldOf = (c: FormCorrection): FormField => ({
  key: c.key, label: c.label, type: c.type, required: true, custom: true, section: 'basic', order: 0, help: c.help ?? null, options: c.options ?? null,
  // 2026-12-21: a photo field takes 1 to the Admin's number of new photos (camera only).
  ...(isPhoto(c) ? { maxItems: Math.min(5, Math.max(1, Math.trunc(Number(c.maxItems ?? 1)) || 1)) } : {}),
});

/** 2026-12-21: a photo field the agency sent back (answered with new camera photos, SA/SubmitFormCorrectionPhotos). */
export const isPhoto = (c: FormCorrection) => c.type === 'photo';

const photosOf = (v: unknown): PhotoData[] => (Array.isArray(v) ? (v as unknown[]).filter((p): p is PhotoData => !!p && typeof p === 'object') : []);

const keyOf = (c: FormCorrection) => `${c.zedId}|${c.certificationType}|${c.form}|${c.key}`;

/**
 * 2026-11-16 (new): the site assessor's Basic Information answers the assessment agency found Not valid on its review
 * (Admin → App Forms → Validation required on the site assessment form). Each shows the agency's remark and the answer
 * sent, and takes the corrected answer, which the agency checks again. Every unit of the assessor under the agency's
 * review (the assessment's local data is gone after the final submit).
 */
export function CorrectionsScreen() {
  // 2026-12-04: the last item scrolls clear of the phone's navigation bar.
  const bottomInset = useBottomInset();
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  // 2026-12-21: photo fields: the camera only (PhotosField without gallery or PDF), stamped as the Basic Information photos.
  const capturer = useSaPhotoCapture();
  const [items, setItems] = useState<FormCorrection[] | null>(null);
  const [answers, setAnswers] = useState<Record<string, unknown>>({});
  const [errors, setErrors] = useState<Record<string, string | null>>({});
  const [busy, setBusy] = useState<string | null>(null);
  const [refreshing, setRefreshing] = useState(false);

  const load = useCallback(async () => {
    if (!(await isNetworkAvailable())) {
      ui.toast(t('corrections.noInternet'));
      setItems(prev => prev ?? []);
      return;
    }
    try {
      setItems(await app.formCorrections());
    } catch {
      setItems(prev => prev ?? []);
    }
  }, [app, ui, t]);

  useEffect(() => {
    load();
  }, [load]);

  const send = async (c: FormCorrection) => {
    const k = keyOf(c);
    const value = answers[k];
    const photos = isPhoto(c) ? photosOf(value) : [];
    if (isPhoto(c) ? photos.length === 0 : value == null || value === '' || (Array.isArray(value) && value.length === 0)) {
      setErrors(e => ({ ...e, [k]: t(isPhoto(c) ? 'corrections.takePhoto' : 'corrections.enterAnswer') }));
      return;
    }
    setBusy(k);
    try {
      const refused = isPhoto(c) ? await app.submitFormCorrectionPhotos(c, photos) : await app.submitFormCorrection(c, value);
      if (refused) {
        setErrors(e => ({ ...e, [k]: refused }));
        return;
      }
      if (isPhoto(c)) {
        // Sent: the server keeps them; the phone's copies are not needed any more.
        setAnswers(a => ({ ...a, [k]: undefined }));
        for (const p of photos) await removePhoto(app.photos, p).catch(() => undefined);
      }
      ui.toast(t('corrections.sent'));
      await load();
    } catch {
      setErrors(e => ({ ...e, [k]: t('corrections.sendFailed') }));
    } finally {
      setBusy(null);
    }
  };

  const onRefresh = async () => {
    setRefreshing(true);
    try {
      await load();
    } finally {
      setRefreshing(false);
    }
  };

  return (
    <Page testID="corrections">
      <HeroHeader title={t('corrections.title')} subtitle={t('corrections.subtitle')} onBack={() => nav.pop()} />
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]} refreshControl={<RefreshControl refreshing={refreshing} onRefresh={onRefresh} colors={[C.primary]} />}>
        {items && items.length === 0 ? (
          <EmptyState icon="check" headline={t('corrections.emptyHeadline')} lines={[t('corrections.emptyText'), t('corrections.emptyRefresh')]} testID="corrections-empty" />
        ) : null}
        {(items ?? []).map(c => {
          const k = keyOf(c);
          return (
            <Card key={k} style={st.card} testID={`correction-${c.key}`}>
              <View style={z.rowBetween}>
                <Text style={z.muted}>{`${c.zedId} · ${c.certificationType}`}</Text>
                <Badge label={t('corrections.notValid')} tone="danger" small />
              </View>
              <Text style={[z.title, { marginTop: 6 }]}>{c.label}</Text>
              {c.remarks ? <Text style={st.remark} testID={`correction-${c.key}-remark`}>{t('corrections.agencyRemark', { Remarks: c.remarks })}</Text> : null}
              {c.value ? <Text style={z.muted}>{t('corrections.answerSent', { Answer: c.value })}</Text> : null}
              <View style={{ marginTop: 10 }}>
                <FormFieldControl
                  field={fieldOf(c)}
                  label={t(isPhoto(c) ? 'corrections.newPhotos' : 'corrections.correctedAnswer')}
                  value={answers[k]}
                  error={errors[k]}
                  onChange={v => {
                    setAnswers(a => ({ ...a, [k]: v }));
                    setErrors(e => ({ ...e, [k]: null }));
                  }}
                  capturer={capturer}
                  store={app.photos}
                />
              </View>
              <ZButton title={t('corrections.send')} onPress={() => send(c)} disabled={busy === k} testID={`correction-${c.key}-send`} />
            </Card>
          );
        })}
      </ZScroll>
    </Page>
  );
}

const st = StyleSheet.create({
  card: { marginBottom: 12 },
  remark: { color: C.danger, marginTop: 4, marginBottom: 4 },
});
