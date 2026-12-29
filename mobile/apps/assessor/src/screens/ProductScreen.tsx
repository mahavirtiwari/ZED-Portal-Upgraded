import React, { useMemo, useState } from 'react';
import { StyleSheet, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import {
  isColumnAsked,
  isUnitValuePair,
  missingDetails,
  pairTitle,
  PhotosField,
  plainFieldLabel,
  productBand,
  productErrors,
  tidyProduct,
  useNavigation,
  useRoute,
  useUi,
  valueOrNull,
  type FormField,
} from '@zed/shared';
import { useSa } from '../app/context';
import { useT } from '../content/texts';
import { CAPACITY_UNITS } from '../forms';
import type { ProductDetails } from '../models';
import { useSaPhotoCapture } from '../photo/capture';
import { C, HeroHeader, Page, ZButton, ZScroll } from '../ui/zed';
import { BulletList, Labelled, RadioPair, SectionBand, Select, TextBox, type Base } from './BasicInfoScreens';

const capacityOf = (p: ProductDetails) => [p.monthlyManufacturingCapacityValue, p.monthlyManufacturingCapacityUnits].filter(Boolean).join(' ');

/** What is missing or wrong in a product, as the product list shows it under the name; null when complete. */
export function productNote(t: ReturnType<typeof useT>, columns: readonly FormField[], p: ProductDetails): string | null {
  const { missing, errors } = productErrors(columns, p, { required: '', aboveCapacity: t('basicInfo.product.aboveCapacity', { Capacity: capacityOf(p) }) });
  if (missing.length) return t('basicInfo.product.missing', { Details: missingDetails(columns, missing) });
  return [...errors.values()].find(Boolean) ?? null;
}

export type ProductScreenParams = { number: number; product: ProductDetails; columns: FormField[]; onSubmit: (p: ProductDetails) => void };

/**
 * 2026-12-29 (the user approved design-mockups/product-details-design.html): one product at the unit on its own page with all its
 * details, as the ZED MSME app asks them. The assessor's own answers: the unit's are never filled in. A product can be saved before
 * everything is filled in: the list says what is missing, and the form cannot be submitted until then.
 */
export function ProductScreen() {
  const app = useSa();
  const nav = useNavigation();
  const ui = useUi();
  const t = useT();
  const insets = useSafeAreaInsets();
  const capturer = useSaPhotoCapture();
  const { number, product, columns, onSubmit } = useRoute<ProductScreenParams>().params;
  const [p, setP] = useState<ProductDetails>(() => ({ ...product }));
  const [checked, setChecked] = useState(false);
  const set = (change: Partial<ProductDetails>) => setP(x => ({ ...x, ...change }));

  const shown = columns.filter(c => isColumnAsked(c, p));
  const { errors } = useMemo(() => productErrors(columns, p, { required: '', aboveCapacity: t('basicInfo.product.aboveCapacity', { Capacity: capacityOf(p) }) }), [columns, p, t]);
  /** A wrong answer shows at once; a missing one turns its label red after Save. */
  const errorOf = (c: FormField): string | null => {
    const e = errors.get(c.key);
    return e ? e : e === '' && checked ? '' : null;
  };
  const text = (c: FormField) => String((p as unknown as Record<string, unknown>)[c.key] ?? '');

  const submit = () => {
    const next = tidyProduct(columns, { ...p, productName: valueOrNull(p.productName ?? '') });
    if (next.productName == null && columns.some(c => c.key === 'productName')) {
      setChecked(true);
      return ui.toast(t('basicInfo.product.nameFirst'));
    }
    const wrong = [...errors.values()].find(Boolean);
    if (wrong) return ui.toast(wrong);
    onSubmit(next);
    nav.pop();
  };

  const card = (key: string, children: React.ReactNode, error?: boolean) => (
    <View key={key} style={[styles.card, error && styles.cardError]} testID={`card-${key}`}>
      {children}
    </View>
  );
  const photoField = (c: FormField) => {
    const key = c.key as 'productPhoto' | 'productDescriptionPhoto';
    const description = key === 'productDescriptionPhoto';
    return (
      <View key={c.key} style={styles.half}>
        <Text style={[styles.small, errorOf(c) != null && styles.bad]}>
          {plainFieldLabel(c.label)}
          {c.required ? <Text style={styles.star}> *</Text> : null}
        </Text>
        <PhotosField
          tile
          photos={p[key] ? [p[key]!] : []}
          onChange={list => set({ [key]: list[0] ?? null })}
          capturer={capturer}
          store={app.photos}
          allowPick={description}
          testID={description ? 'product-description-photo' : 'product-photo'}
        />
        {c.help ? <Text style={styles.hint}>{c.help}</Text> : null}
      </View>
    );
  };
  const testId = (c: FormField) =>
    ({
      productName: 'product-name',
      monthlyManufacturingCapacityValue: 'product-capacity-value',
      monthlyManufacturingCapacityUnits: 'product-capacity-units',
      monthlyUtilizationValue: 'product-util-value',
      monthlyUtilizationUnits: 'product-util-units',
    })[c.key] ?? `product-${c.key}`;
  const unitSelect = (c: FormField, base: Base) => {
    const locked = c.key === 'monthlyUtilizationUnits';
    return (
      <Select
        {...base}
        items={c.options?.length ? c.options : CAPACITY_UNITS}
        value={locked ? p.monthlyManufacturingCapacityUnits ?? text(c) : text(c)}
        onChange={v => set(c.key === 'monthlyManufacturingCapacityUnits' ? { monthlyManufacturingCapacityUnits: v, monthlyUtilizationUnits: v } : { [c.key]: v })}
        locked={locked ? t('basicInfo.utilizationNote') : undefined}
        testID={testId(c)}
      />
    );
  };
  const control = (c: FormField) => {
    const base: Base = { label: c.label, required: c.required, error: errorOf(c), help: c.help };
    switch (c.key) {
      case 'exported':
        return <RadioPair {...base} value={p.exported ?? null} onChange={v => set({ exported: v })} testID="product-exported" />;
      case 'domesticCustomers':
      case 'internationalCustomers':
        return <BulletList {...base} value={text(c)} onChange={v => set({ [c.key]: v })} testID={c.key === 'domesticCustomers' ? 'product-domestic' : 'product-international'} />;
      default:
        return c.type === 'dropdown' ? (
          unitSelect(c, base)
        ) : (
          <TextBox {...base} value={text(c)} onChange={v => set({ [c.key]: v })} numeric={c.type === 'number'} maxLength={c.maxLength} testID={testId(c)} />
        );
    }
  };
  /** A unit and its value as one question; under it the wrong value's reason, else the unit's hint ("Same unit as the capacity."). */
  const pair = (unit: FormField, value: FormField) => {
    const reason = errorOf(value) || errorOf(unit);
    const red = (c: FormField) => (errorOf(c) != null ? '' : null);
    return (
      <Labelled label={pairTitle(unit, value)} required={unit.required || value.required} error={red(unit) ?? red(value)} testID={`pair-${value.key}`}>
        <View style={styles.row}>
          <View style={styles.half}>
            <Text style={styles.small}>{t('basicInfo.value')}</Text>
            <TextBox value={text(value)} onChange={v => set({ [value.key]: v })} numeric maxLength={value.maxLength} error={red(value)} testID={testId(value)} />
          </View>
          <View style={styles.half}>
            <Text style={styles.small}>{t('basicInfo.unit')}</Text>
            {unitSelect(unit, { error: red(unit) })}
          </View>
        </View>
        {reason ? (
          <Text style={styles.reason} testID={`reason-${value.key}`}>
            {reason}
          </Text>
        ) : unit.help ? (
          <Text style={styles.hint}>{unit.help}</Text>
        ) : null}
      </Labelled>
    );
  };

  const titles = { product: t('basicInfo.product.band'), customers: t('basicInfo.product.customersBand'), capacity: t('basicInfo.product.capacityBand') };
  const body = (['product', 'customers', 'capacity'] as const).map(band => {
    const list = shown.filter(c => productBand(c) === band);
    if (list.length === 0) return null;
    const cards: React.ReactNode[] = [];
    const photos = list.filter(c => c.type === 'photo');
    for (let i = 0; i < list.length; i++) {
      const c = list[i]!;
      const next = list[i + 1];
      if (c.type === 'photo') {
        if (c === photos[0]) cards.push(card('product-photos', <View style={styles.photos}>{photos.map(photoField)}</View>, photos.some(x => errorOf(x) != null)));
      } else if (next && isUnitValuePair(c, next)) {
        cards.push(card(next.key, pair(c, next), errorOf(c) != null || errorOf(next) != null));
        i++;
      } else cards.push(card(c.key, control(c), errorOf(c) != null));
    }
    return (
      <React.Fragment key={band}>
        <SectionBand title={titles[band]} />
        {cards}
      </React.Fragment>
    );
  });

  return (
    <Page testID="product-page">
      <HeroHeader title={t('basicInfo.product.title', { Number: number })} subtitle={app.zedId} onBack={() => nav.pop()} />
      <ZScroll keyboardShouldPersistTaps="handled" contentContainerStyle={[styles.content, { paddingBottom: 32 + insets.bottom }]}>
        {body}
        <ZButton title={t('basicInfo.row.saveProduct')} onPress={submit} style={styles.save} testID="product-submit" />
      </ZScroll>
    </Page>
  );
}

const styles = StyleSheet.create({
  content: { paddingTop: 4 },
  card: { backgroundColor: C.surface, borderRadius: 12, borderWidth: 1, borderColor: C.border, padding: 14, paddingBottom: 0, marginHorizontal: 16, marginBottom: 10 },
  cardError: { borderColor: C.danger },
  row: { flexDirection: 'row', gap: 10 },
  photos: { flexDirection: 'row', gap: 10, marginBottom: 14 },
  half: { flex: 1, minWidth: 0 },
  small: { fontSize: 12, fontWeight: '600', color: C.tSecondary, marginBottom: 6 },
  bad: { color: C.danger },
  star: { color: C.danger },
  hint: { fontSize: 12, color: C.tMuted, marginTop: -6 },
  reason: { fontSize: 12, fontWeight: '600', color: C.danger, marginTop: -6 },
  save: { marginHorizontal: 16, marginTop: 8 },
});
