import React, { useCallback, useEffect, useState } from 'react';
import { ActivityIndicator, Image, Pressable, StyleSheet, Text, View } from 'react-native';
import { fileUri, useNavigation, useUi, zedDevice } from '@zed/shared';
import { useSa } from '../app/context';
import { useT } from '../content/texts';
import type { UnitAnswer, UnitDetails, UnitProduct } from '../models';
import { formatDate } from '../portfolio';
import { C, Card, EmptyState, HeroHeader, Page, SectionLabel, Strip, useBottomInset, z, ZIcon, ZScroll } from '../ui/zed';

/**
 * 2027-01-02 (rule 73, the user approved designs/rule-73-unit-details-view-only.png): the basic information the unit filled in its
 * app, for the lead assessor to read only. The last answer is kept with the case for a unit without network; the photos are
 * downloaded when they are shown and are not kept.
 */
export function UnitDetailsScreen() {
  const app = useSa();
  const nav = useNavigation();
  const t = useT();
  const bottomInset = useBottomInset();
  const d = app.details!;
  const [data, setData] = useState<UnitDetails | null>(d.unitDetails ?? null);
  const [state, setState] = useState<'loading' | 'ready' | 'failed'>('loading');
  const [open, setOpen] = useState(0);
  const unit = { saId: app.saId, zedId: app.zedId, certificationType: d.certificationType ?? '' };

  const load = useCallback(async () => {
    setState('loading');
    try {
      const r = await app.api.unitDetails(unit);
      if (String(r?.status ?? '') !== '1') return setState('failed');
      const { status: _s, errorMessage: _e, ...answer } = r as UnitDetails & { status?: unknown; errorMessage?: unknown };
      setData(answer);
      setState('ready');
      if (app.details === d) {
        d.unitDetails = answer;
        await app.update();
      }
    } catch {
      setState('failed');
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [app, d]);

  useEffect(() => {
    load().catch(() => undefined);
  }, [load]);

  const products = data?.products ?? [];
  const site = data?.sitePhotos ?? [];
  const materials = data?.rawMaterials ?? [];
  const answers = data?.answers ?? [];
  const filledOn = formatDate(data?.filledOn);
  const photo = (name: string, caption: string) => <UnitPhoto key={name} url={app.api.unitPhotoUrl({ ...unit, name })} name={name} token={app.session.appToken} caption={caption} />;

  return (
    <Page testID="unit-details">
      <HeroHeader title={t('unitDetails.title')} subtitle={app.zedId} onBack={() => nav.pop()} />
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]}>
        {!data ? (
          state === 'loading' ? (
            <ActivityIndicator color={C.primary} size="large" style={{ marginTop: 48 }} testID="unit-details-loading" />
          ) : (
            <EmptyState icon="info" headline={t('unitDetails.failed.title')} lines={[t('unitDetails.failed.text')]} cta={t('unitDetails.retry')} onCta={load} testID="unit-details-failed" />
          )
        ) : (
          <>
            {state === 'failed' ? <Strip tone="warning" text={t('unitDetails.kept')} /> : null}
            <View style={st.note} testID="unit-details-note">
              <ZIcon name="eye" size={20} color={C.infoText} />
              <View style={{ flex: 1, marginLeft: 10 }}>
                <Text style={[z.title, { color: C.infoText, fontSize: 14 }]}>{t('unitDetails.note.title')}</Text>
                <Text style={[z.sub, { marginTop: 2 }]}>{filledOn ? t('unitDetails.note.text', { Date: filledOn }) : t('unitDetails.note.noDate')}</Text>
              </View>
            </View>

            {site.length ? (
              <>
                <SectionLabel label={t('unitDetails.sitePhotos')} />
                <Card>
                  <View style={st.photos}>{site.map((name, i) => photo(name, t('unitDetails.photo', { No: i + 1 })))}</View>
                </Card>
              </>
            ) : null}

            {products.length ? <SectionLabel label={t('unitDetails.products', { Count: products.length })} /> : null}
            {products.map((p, i) => (
              <ProductCard key={i} no={i + 1} product={p} open={open === i} onToggle={() => setOpen(open === i ? -1 : i)} photo={photo} />
            ))}

            {data.rawMaterial || materials.length ? (
              <>
                <SectionLabel label={t('unitDetails.rawMaterial')} />
                <Card testID="unit-raw-material">
                  {data.rawMaterial ? <Answer answer={data.rawMaterial} last={!materials.length} photo={photo} /> : null}
                  {materials.length ? (
                    <View style={data.rawMaterial ? { marginTop: 12 } : null}>
                      <View style={[st.tr, st.th]}>
                        <Text style={[st.thText, st.c1]}>{t('unitDetails.rawMaterial.name')}</Text>
                        <Text style={[st.thText, st.c2]}>{t('unitDetails.rawMaterial.imported')}</Text>
                        <Text style={[st.thText, st.c3]}>{t('unitDetails.rawMaterial.country')}</Text>
                      </View>
                      {materials.map((m, i) => (
                        <View key={i} style={[st.tr, i < materials.length - 1 && st.divider]}>
                          <Text style={[z.body, st.c1]}>{m.name}</Text>
                          <Text style={[z.body, st.c2]}>{m.percentage ? `${m.percentage}%` : '–'}</Text>
                          <Text style={[z.body, st.c3]}>{m.country || '–'}</Text>
                        </View>
                      ))}
                    </View>
                  ) : null}
                </Card>
              </>
            ) : null}

            {answers.length ? (
              <>
                <SectionLabel label={t('unitDetails.other')} />
                <Card testID="unit-other">
                  {answers.map((a, i) => (
                    <Answer key={i} answer={a} last={i === answers.length - 1} photo={photo} />
                  ))}
                </Card>
              </>
            ) : null}
          </>
        )}
      </ZScroll>
    </Page>
  );
}

type PhotoOf = (name: string, caption: string) => React.ReactNode;

/** A product: its number, name and export; tapping opens its photos and details (one product open at a time). */
function ProductCard({ no, product, open, onToggle, photo }: { no: number; product: UnitProduct; open: boolean; onToggle: () => void; photo: PhotoOf }) {
  const t = useT();
  const answers = product.answers ?? [];
  return (
    <Card testID={`unit-product-${no}`}>
      <Pressable style={z.rowCenter} onPress={onToggle} accessibilityRole="button" accessibilityState={{ expanded: open }} testID={`unit-product-${no}-head`}>
        <View style={st.no}>
          <Text style={st.noText}>{no}</Text>
        </View>
        <View style={{ flex: 1, marginHorizontal: 12 }}>
          <Text style={z.title}>{product.name}</Text>
          {product.exported ? <Text style={[z.sub, { color: C.tMuted, marginTop: 2 }]}>{t('unitDetails.exported', { Answer: product.exported })}</Text> : null}
        </View>
        <View style={open ? { transform: [{ rotate: '180deg' }] } : null}>
          <ZIcon name="chevron-down" size={20} color={C.tMuted} />
        </View>
      </Pressable>
      {open ? (
        <View style={{ marginTop: 12 }} testID={`unit-product-${no}-body`}>
          {product.photo || product.descriptionPhoto ? (
            <View style={[st.photos, { marginBottom: answers.length ? 8 : 0 }]}>
              {product.photo ? photo(product.photo, t('unitDetails.productPhoto')) : null}
              {product.descriptionPhoto ? photo(product.descriptionPhoto, t('unitDetails.productLabel')) : null}
            </View>
          ) : null}
          {answers.map((a, i) => (
            <Answer key={i} answer={a} last={i === answers.length - 1} photo={photo} />
          ))}
        </View>
      ) : null}
    </Card>
  );
}

function Answer({ answer, last, photo }: { answer: UnitAnswer; last?: boolean; photo: PhotoOf }) {
  const t = useT();
  const items = answer.items ?? [];
  const photos = answer.photos ?? [];
  return (
    <View style={[st.answer, !last && st.divider]}>
      <Text style={z.muted}>{answer.label}</Text>
      {items.length ? (
        <View style={st.chips}>
          {items.map(x => (
            <View key={x} style={st.chip}>
              <Text style={st.chipText}>{x}</Text>
            </View>
          ))}
        </View>
      ) : answer.value || !photos.length ? (
        <Text style={[z.body, st.value, !answer.value && { color: C.tMuted, fontWeight: '500' }]}>{answer.value || t('unitDetails.notFilled')}</Text>
      ) : null}
      {photos.length ? <View style={[st.photos, { marginTop: 8 }]}>{photos.map((name, i) => photo(name, t('unitDetails.photo', { No: i + 1 })))}</View> : null}
    </View>
  );
}

/** A photo of the unit, downloaded with the sign-in token when it is shown; a tap opens it full size. */
function UnitPhoto({ url, name, token, caption }: { url: string; name: string; token: string | null; caption: string }) {
  const t = useT();
  const ui = useUi();
  const [path, setPath] = useState<string | null>(null);
  const [busy, setBusy] = useState(true);
  const isPdf = name.toLowerCase().endsWith('.pdf');

  const load = useCallback(async (): Promise<string | null> => {
    setBusy(true);
    try {
      const local = await zedDevice().downloadFile(url, name, token);
      setPath(local);
      return local;
    } catch {
      return null;
    } finally {
      setBusy(false);
    }
  }, [url, name, token]);

  useEffect(() => {
    // A document has no picture to show: it is downloaded when it is opened.
    if (isPdf) setBusy(false);
    else load().catch(() => undefined);
  }, [isPdf, load]);

  const show = async () => {
    if (busy) return;
    const first = !path;
    const local = path ?? (await load());
    if (!local) return ui.toast(t('unitDetails.photoFailed'), { long: true });
    if (isPdf) zedDevice().openPdf(local, name);
    else if (!first) zedDevice().openImage(local);
  };

  return (
    <Pressable style={st.photo} onPress={show} accessibilityRole="button" accessibilityLabel={caption} testID={`unit-photo-${name}`}>
      <View style={st.frame}>
        {path && !isPdf ? (
          <Image source={{ uri: fileUri(path) }} style={StyleSheet.absoluteFill} resizeMode="cover" />
        ) : busy ? (
          <ActivityIndicator color={C.primary} />
        ) : (
          <>
            <ZIcon name={isPdf ? 'document' : 'image'} size={24} color={C.tMuted} />
            {isPdf ? null : <Text style={[z.muted, { marginTop: 4, textAlign: 'center' }]}>{t('unitDetails.photoLoad')}</Text>}
          </>
        )}
      </View>
      <Text style={[z.muted, { marginTop: 6 }]}>{caption}</Text>
    </Pressable>
  );
}

const st = StyleSheet.create({
  note: { flexDirection: 'row', backgroundColor: C.infoBg, borderRadius: 14, padding: 14, marginBottom: 12 },
  photos: { flexDirection: 'row', flexWrap: 'wrap', justifyContent: 'space-between', rowGap: 12 },
  photo: { width: '48.5%' },
  frame: { width: '100%', aspectRatio: 1.7, borderRadius: 10, backgroundColor: C.muted, overflow: 'hidden', alignItems: 'center', justifyContent: 'center', padding: 6 },
  no: { minWidth: 32, height: 32, borderRadius: 9, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', paddingHorizontal: 6 },
  noText: { fontSize: 14, fontWeight: '800', color: C.primaryText },
  answer: { paddingVertical: 10 },
  value: { fontWeight: '600', marginTop: 3, lineHeight: 20 },
  divider: { borderBottomColor: C.divider, borderBottomWidth: 1 },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginTop: 6 },
  chip: { backgroundColor: C.primaryBg, borderRadius: 13, paddingHorizontal: 12, paddingVertical: 4 },
  chipText: { fontSize: 12, fontWeight: '700', color: C.primaryText },
  tr: { flexDirection: 'row', paddingVertical: 10, paddingHorizontal: 8 },
  th: { backgroundColor: C.muted, borderRadius: 6 },
  thText: { fontSize: 12, fontWeight: '700', color: C.tSecondary },
  c1: { flex: 5, paddingRight: 8 },
  c2: { flex: 3, paddingRight: 8 },
  c3: { flex: 4 },
});
