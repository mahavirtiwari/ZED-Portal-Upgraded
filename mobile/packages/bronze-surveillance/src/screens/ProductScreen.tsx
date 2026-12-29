import React, { useMemo, useState } from 'react';
import { ScrollView, StyleSheet, Text, View } from 'react-native';
import {
  dimens,
  FieldHelp,
  htmlToPlain,
  isColumnAsked,
  missingDetails,
  PhotosField,
  productErrors,
  ScreenFrame,
  SelectionPicker,
  TextField,
  tidyProduct,
  useAppText,
  useRoute,
  useUi,
  valueOrNull,
  YesNo,
  ZedButton,
  type FormField,
} from '@zed/shared';
import { useNavigation } from '../app/nav';
import { useMsme } from '../app/context';
import { useScreenCapture } from '../components/capture';
import { CAPACITY_UNITS } from '../forms';
import type { ProductDetails } from '../models';

/** The Admin's wording (Admin → Texts) of a product's key, else the standard one. */
export function useProductText(key: string, fallback: string, fields?: Record<string, string | number>): string {
  const t = useAppText(`app.msme.basicInfo.${key}`, fields);
  const plain = t ? htmlToPlain(t.html).trim() : '';
  return plain || Object.entries(fields ?? {}).reduce((s, [k, v]) => s.split(`{{${k}}}`).join(String(v)), fallback);
}

function useMessages() {
  const above = useProductText('product.aboveCapacity', 'The utilisation cannot be more than the capacity ({{Capacity}}).', { Capacity: '{{Capacity}}' });
  return (p: ProductDetails) => ({ required: '', aboveCapacity: above.replace('{{Capacity}}', [p.monthlyManufacturingCapacityValue, p.monthlyManufacturingCapacityUnits].filter(Boolean).join(' ')) });
}

/** What is missing or wrong in a product, as the product list shows it under the name; null when complete. */
export function useProductNote(columns: readonly FormField[]): (p: ProductDetails) => string | null {
  const missingText = useProductText('product.missing', 'Please fill in: {{Details}}', { Details: '{{Details}}' });
  const messages = useMessages();
  return p => {
    const { missing, errors } = productErrors(columns, p, messages(p));
    if (missing.length) return missingText.replace('{{Details}}', missingDetails(columns, missing));
    return [...errors.values()].find(Boolean) ?? null;
  };
}

export type ProductScreenParams = { number: number; product: ProductDetails; columns: FormField[]; onSubmit: (p: ProductDetails) => void };

/**
 * 2026-12-29 (approved design product-details-design.html): one product on its own page with all its details, as in the assessment
 * of ZED SA and in ZED MSME, with this module's own controls. Only for a surveillance paid with the details of each product.
 */
export function ProductScreen() {
  const app = useMsme();
  const nav = useNavigation();
  const ui = useUi();
  const capturer = useScreenCapture('toast');
  const { number, product, columns, onSubmit } = useRoute<ProductScreenParams>().params;
  const [p, setP] = useState<ProductDetails>(() => ({ ...product }));
  const [checked, setChecked] = useState(false);
  const title = useProductText('product.title', 'Product {{Number}}', { Number: number });
  const save = useProductText('product.save', 'Save product');
  const nameFirst = useProductText('product.nameFirst', 'Please enter the name of the product.');
  const messages = useMessages();
  const { errors } = useMemo(() => productErrors(columns, p, messages(p)), [columns, p, messages]);
  const set = (change: Partial<ProductDetails>) => setP(x => ({ ...x, ...change }));
  const errorOf = (c: FormField) => {
    const e = errors.get(c.key);
    return e ? e : e === '' && checked ? '' : null;
  };

  const submit = () => {
    const next = tidyProduct(columns, { ...p, productName: valueOrNull(p.productName ?? '') });
    if (next.productName == null && columns.some(c => c.key === 'productName')) {
      setChecked(true);
      return ui.toast(nameFirst, { long: true });
    }
    const wrong = [...errors.values()].find(Boolean);
    if (wrong) return ui.toast(wrong, { long: true });
    onSubmit(next);
    nav.pop();
  };

  const control = (c: FormField) => {
    const value = String((p as unknown as Record<string, unknown>)[c.key] ?? '');
    const testID = `product-${c.key}`;
    if (c.type === 'photo') {
      const key = c.key as 'productPhoto' | 'productDescriptionPhoto';
      return (
        <PhotosField
          label={c.label}
          photos={p[key] ? [p[key]!] : []}
          onChange={list => set({ [key]: list[0] ?? null })}
          capturer={capturer}
          store={app.photos}
          allowPick={key === 'productDescriptionPhoto'}
          testID={testID}
        />
      );
    }
    if (c.key === 'exported') return <YesNo label={c.label} value={p.exported ?? null} onChange={v => set({ exported: v })} error={errorOf(c)} testID={testID} />;
    if (c.key === 'monthlyUtilizationUnits')
      // Always the capacity's unit (its help says so).
      return (
        <View style={styles.locked}>
          <Text style={styles.lockedLabel}>{c.label}</Text>
          <Text style={styles.lockedValue} testID={testID}>
            {p.monthlyManufacturingCapacityUnits || '\u2014'}
          </Text>
        </View>
      );
    if (c.type === 'dropdown')
      return <SelectionPicker label={c.label} items={c.options?.length ? c.options : CAPACITY_UNITS} value={value} onChange={v => set({ [c.key]: v, monthlyUtilizationUnits: v })} error={errorOf(c)} testID={testID} />;
    return <TextField label={c.label} value={value} onChange={v => set({ [c.key]: v })} numeric={c.type === 'number'} voice={c.type !== 'number'} error={errorOf(c)} testID={testID} />;
  };

  return (
    <ScreenFrame title={title} backBar={{ zedId: app.user?.MsmeDetails?.ZedId, onBack: () => nav.pop() }} testID="product-page">
      <ScrollView keyboardShouldPersistTaps="handled">
        <View style={styles.container}>
          {columns
            .filter(c => isColumnAsked(c, p))
            .map(c => (
              <View key={c.key}>
                {control(c)}
                <FieldHelp text={c.help} />
              </View>
            ))}
          <ZedButton title={save} allCaps={false} onPress={submit} testID="product-submit" />
        </View>
      </ScrollView>
    </ScreenFrame>
  );
}

const styles = StyleSheet.create({
  container: { margin: dimens.padding2, padding: dimens.padding1 },
  locked: { backgroundColor: '#EEF2F3', borderRadius: 5, padding: 10, marginVertical: 6 },
  lockedLabel: { fontSize: 13, fontWeight: '600', color: '#45585C' },
  lockedValue: { fontSize: 14, color: '#1D2327', marginTop: 4 },
});
