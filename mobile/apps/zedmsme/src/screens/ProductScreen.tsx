import React, { useEffect, useMemo, useState } from 'react';
import { ScrollView, StyleSheet, Text, View } from 'react-native';
import {
  isColumnAsked,
  isUnitValuePair,
  missingDetails,
  pairTitle,
  PhotosField,
  plainFieldLabel,
  productBand,
  productErrors,
  ScreenFrame,
  tidyProduct,
  useBrandTheme,
  useNavigation,
  useRoute,
  useUi,
  valueOrNull,
  ZedButton,
  ZedTextInput,
  type FormField,
  type PhotoData,
  type ProductBand,
} from '@zed/shared';
import { useMsme } from '../app/context';
import { BI, BulletList, Labelled, NumberBox, QuestionCard, SectionBand, Select, useBasicInfoText, YesNoButtons, type Base } from '../components/BasicInfoCards';
import { useScreenCapture } from '../components/capture';
import { CAPACITY_UNITS } from '../forms';
import type { ProductDetails } from '../models';

/** What is missing or wrong in a product, as the product list shows it under the name; null when complete. */
export function useProductNote(columns: readonly FormField[]): (p: ProductDetails) => string | null {
  const missingText = useBasicInfoText('product.missing', 'Please fill in: {{Details}}', { Details: '{{Details}}' });
  const above = useAboveCapacityText();
  return p => {
    const { missing, errors } = productErrors(columns, p, { required: '', aboveCapacity: above(p) });
    if (missing.length) return missingText.replace('{{Details}}', missingDetails(columns, missing));
    return [...errors.values()].find(Boolean) ?? null;
  };
}

function useAboveCapacityText(): (p: ProductDetails) => string {
  const text = useBasicInfoText('product.aboveCapacity', 'The utilisation cannot be more than the capacity ({{Capacity}}).', { Capacity: '{{Capacity}}' });
  return p => text.replace('{{Capacity}}', [p.monthlyManufacturingCapacityValue, p.monthlyManufacturingCapacityUnits].filter(Boolean).join(' '));
}

export type ProductScreenParams = {
  /** Its number in the list ("Product 1"). */
  number: number;
  product: ProductDetails;
  columns: FormField[];
  onSubmit: (p: ProductDetails) => void;
};

/**
 * 2026-12-29 (the user approved design-mockups/product-details-design.html): one product on its own full page with all its details:
 * its name, "exported" and photos, its customers (the international ones only when it is exported), its monthly capacity and the
 * utilisation, which is in the capacity's unit and never above it. A product can be saved before everything is filled in: the list
 * says what is missing, and the form cannot be submitted until then.
 */
export function ProductScreen() {
  const app = useMsme();
  const nav = useNavigation();
  const ui = useUi();
  const theme = useBrandTheme();
  const capturer = useScreenCapture('toast');
  const { number, product, columns, onSubmit } = useRoute<ProductScreenParams>().params;
  const [p, setP] = useState<ProductDetails>(() => ({ ...product }));
  const [checked, setChecked] = useState(false);
  const title = useBasicInfoText('product.title', 'Product {{Number}}', { Number: number });
  const bands: Record<ProductBand, string> = {
    product: useBasicInfoText('product.band', 'Product'),
    customers: useBasicInfoText('product.customersBand', 'Customers of this product'),
    capacity: useBasicInfoText('product.capacityBand', 'Monthly capacity of this product'),
  };
  const save = useBasicInfoText('product.save', 'Save product');
  const nameFirst = useBasicInfoText('product.nameFirst', 'Please enter the name of the product.');
  const valueLabel = useBasicInfoText('value', 'Value');
  const unitLabel = useBasicInfoText('unit', 'Unit');
  const lockedNote = useBasicInfoText('utilizationNote', 'The utilization is in the same unit as the manufacturing capacity.');
  const above = useAboveCapacityText();
  const set = (change: Partial<ProductDetails>) => setP(x => ({ ...x, ...change }));

  // A photo whose stored copy is gone is dropped when the product opens, so that it can be taken again (2026-12-01).
  useEffect(() => {
    let open = true;
    const gone = async (photo: PhotoData | null | undefined) => photo != null && (await app.photos.get(photo.photoId))?.photoPath == null;
    Promise.all([gone(product.productPhoto), gone(product.productDescriptionPhoto)])
      .then(([photo, description]) => {
        if (open && (photo || description)) setP(x => ({ ...x, ...(photo ? { productPhoto: null } : {}), ...(description ? { productDescriptionPhoto: null } : {}) }));
      })
      .catch(() => undefined);
    return () => {
      open = false;
    };
  }, [app, product]);

  const shown = columns.filter(c => isColumnAsked(c, p));
  const { errors } = useMemo(() => productErrors(columns, p, { required: '', aboveCapacity: above(p) }), [columns, p, above]);
  /** A wrong answer shows at once; a missing one turns its label red after Save. */
  const errorOf = (c: FormField): string | null => {
    const e = errors.get(c.key);
    return e ? e : e === '' && checked ? '' : null;
  };

  const submit = () => {
    const next = tidyProduct(columns, { ...p, productName: valueOrNull(p.productName ?? '') });
    const wrong = [...errors.values()].find(Boolean);
    if (next.productName == null && columns.some(c => c.key === 'productName')) {
      setChecked(true);
      return ui.toast(nameFirst, { long: true });
    }
    if (wrong) return ui.toast(wrong, { long: true });
    onSubmit(next);
    nav.pop();
  };

  const text = (c: FormField) => String((p as unknown as Record<string, unknown>)[c.key] ?? '');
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
  const card = (key: string, children: React.ReactNode, error?: boolean) => (
    <QuestionCard key={key} error={error} testID={`card-${key}`}>
      {children}
    </QuestionCard>
  );
  const control = (c: FormField) => {
    const base: Base = { label: c.label, required: c.required, error: errorOf(c), help: c.help };
    switch (c.key) {
      case 'exported':
        return <YesNoButtons {...base} value={p.exported ?? null} onChange={v => set({ exported: v })} testID="product-exported" />;
      case 'domesticCustomers':
      case 'internationalCustomers':
        return (
          <BulletList {...base} value={text(c)} onChange={v => set({ [c.key]: v })} testID={c.key === 'domesticCustomers' ? 'product-domestic' : 'product-international'} />
        );
      default:
        return (
          <Labelled {...base}>
            {c.type === 'number' ? (
              <NumberBox value={text(c)} onChange={v => set({ [c.key]: v })} maxLength={c.maxLength} error={errorOf(c)} testID={testId(c)} />
            ) : c.type === 'dropdown' ? (
              unitSelect(c)
            ) : (
              <ZedTextInput
                style={[styles.text, errorOf(c) != null && styles.textBad]}
                value={text(c)}
                onChangeText={v => set({ [c.key]: v })}
                maxLength={c.maxLength ?? undefined}
                multiline
                testID={testId(c)}
              />
            )}
          </Labelled>
        );
    }
  };
  const testId = (c: FormField) =>
    ({ productName: 'product-name', monthlyManufacturingCapacityValue: 'product-capacity-value', monthlyUtilizationValue: 'product-util-value' })[c.key] ?? `product-${c.key}`;
  const unitSelect = (c: FormField) => {
    const locked = c.key === 'monthlyUtilizationUnits';
    return (
      <Select
        items={c.options?.length ? c.options : CAPACITY_UNITS}
        value={locked ? p.monthlyManufacturingCapacityUnits ?? text(c) : text(c)}
        onChange={v => set(c.key === 'monthlyManufacturingCapacityUnits' ? { monthlyManufacturingCapacityUnits: v, monthlyUtilizationUnits: v } : { [c.key]: v })}
        title={c.label}
        locked={locked}
        lockedNote={lockedNote}
        error={errorOf(c)}
        testID={locked ? 'product-util-units' : 'product-capacity-units'}
      />
    );
  };
  /** A unit and its value as one question; under it the wrong value's reason, else the unit's hint ("Same unit as the capacity."). */
  const pair = (unit: FormField, value: FormField) => {
    const reason = errorOf(value) || errorOf(unit);
    return (
      <Labelled label={pairTitle(unit, value)} required={unit.required || value.required} error={errorOf(unit) != null || errorOf(value) != null ? '' : null} testID={`pair-${value.key}`}>
        <View style={styles.row}>
          <View style={styles.half}>
            <Text style={styles.small}>{valueLabel}</Text>
            <NumberBox value={text(value)} onChange={v => set({ [value.key]: v })} maxLength={value.maxLength} error={errorOf(value)} testID={testId(value)} />
          </View>
          <View style={styles.half}>
            <Text style={styles.small}>{unitLabel}</Text>
            {unitSelect(unit)}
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

  const body = (['product', 'customers', 'capacity'] as const).map(band => {
    const list = shown.filter(c => productBand(c) === band);
    if (list.length === 0) return null;
    const cards: React.ReactNode[] = [];
    const photos = list.filter(c => c.type === 'photo');
    for (let i = 0; i < list.length; i++) {
      const c = list[i]!;
      const next = list[i + 1];
      if (c.type === 'photo') {
        if (c === photos[0]) cards.push(card('product-photos', <View style={styles.row}>{photos.map(photoField)}</View>, photos.some(x => errorOf(x) != null)));
      } else if (next && isUnitValuePair(c, next)) {
        cards.push(card(next.key, pair(c, next), errorOf(c) != null || errorOf(next) != null));
        i++;
      } else cards.push(card(c.key, control(c), errorOf(c) != null));
    }
    return (
      <React.Fragment key={band}>
        <SectionBand title={bands[band]} answered={0} total={0} testID={`product-band-${band}`} />
        {cards}
      </React.Fragment>
    );
  });

  return (
    <ScreenFrame title={title} backBar={{ zedId: app.user?.MsmeDetails?.ZedId, onBack: () => nav.pop() }} testID="product-page">
      <ScrollView keyboardShouldPersistTaps="handled" style={styles.page} contentContainerStyle={styles.content}>
        {body}
        <ZedButton title={save} allCaps={false} onPress={submit} style={[styles.save, { backgroundColor: theme?.mid ?? BI.chipText }]} testID="product-submit" />
      </ScrollView>
    </ScreenFrame>
  );
}

const styles = StyleSheet.create({
  page: { backgroundColor: BI.page },
  content: { paddingTop: 12, paddingBottom: 16 },
  row: { flexDirection: 'row', gap: 10, marginBottom: 6 },
  half: { flex: 1, minWidth: 0 },
  small: { fontSize: 12, fontWeight: '600', color: BI.muted, marginBottom: 5 },
  bad: { color: BI.error },
  star: { color: BI.star },
  hint: { fontSize: 12, color: BI.muted, marginTop: 2, marginBottom: 4 },
  reason: { fontSize: 12, fontWeight: '600', color: BI.error, marginTop: 2, marginBottom: 4 },
  text: { minHeight: 44, borderRadius: 10, borderWidth: 1, borderColor: BI.border, backgroundColor: BI.surface, paddingHorizontal: 12, paddingVertical: 10, fontSize: 14, color: BI.text },
  textBad: { borderColor: BI.error },
  save: { marginHorizontal: 14, borderRadius: 10 },
});
