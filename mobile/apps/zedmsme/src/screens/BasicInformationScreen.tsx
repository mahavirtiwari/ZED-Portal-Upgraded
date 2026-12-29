import React, { useEffect, useMemo, useRef, useState, useSyncExternalStore } from 'react';
import { ScrollView, StyleSheet, Text, View } from 'react-native';
import {
  caseFormKey,
  CustomFormField,
  DATA_ERROR,
  htmlToPlain,
  isFormChangedRefusal,
  isNetworkAvailable,
  isNetworkError,
  isSuccess,
  isProductWise,
  isUnitValuePair,
  MultiRow,
  pairTitle,
  PhotosField,
  plainFieldLabel,
  productColumns,
  ProductList,
  REQUIRED,
  RowsFormField,
  ScreenFrame,
  useAppText,
  useNavigation,
  useRoute,
  useUi,
  ZedButton,
  type FormDefinition,
  type FormField,
} from '@zed/shared';
import countries from '../assets/countries.json';
import { useMsme } from '../app/context';
import type { MsmeApp } from '../app/MsmeApp';
import { BI, BulletList, CheckChips, Labelled, NumberBox, QuestionCard, SectionBand, Select, useBasicInfoText, YesNoButtons, type Base } from '../components/BasicInfoCards';
import { randomUuid, useScreenCapture } from '../components/capture';
import { basicInfoValue, CAPACITY_UNITS, ENERGY_SOURCES, isShown, MSME_BASIC_INFO, stampFormAnswers, validateBasicInformation } from '../forms';
import {
  certificationDetailsOf,
  certificationLabel,
  newBasicInformation,
  normalizeBasicInformation,
  YES,
  type BasicInformation,
  type CertificationType,
  type ProductDetails,
  type RawMaterialDetails,
} from '../models';
import { queueBasicInfo, syncNow } from '../sync/queue';
import { submitBasicInformation } from '../sync/submissions';
import { isAlreadySubmitted } from '../sync/submitted';
import { useProductNote, type ProductScreenParams } from './ProductScreen';
import { ProductDialog, RawMaterialDialog } from './RowInfoDialog';

export { CAPACITY_UNITS, ENERGY_SOURCES };

const countryNames = () => (countries as Array<{ name?: string }>).map(c => c.name ?? '').filter(Boolean);

/** The Basic Information form in use (the server's, kept for offline use, else the app's own); re-renders on change. */
function useBasicInfoForm(app: MsmeApp, key: string): FormDefinition {
  useSyncExternalStore(
    l => app.forms.subscribe(l),
    () => app.forms.getRevision(),
  );
  return app.forms.get(key);
}

/**
 * BasicInformationActivity. New in V4: built from the Admin's form (docs/mobile/APP-FORMS.md): fields, labels, help,
 * order and required come from the definition; standard fields keep their legacy controls; the Admin's own fields
 * are added. The answers are kept in the draft as they are entered (the legacy screen kept them only on Proceed).
 * 2026-12-20 (the user approved design-mockups/msme-app-basic-info-design.html): entered the ZED SA way (numbered cards,
 * section bands with progress, Yes/No buttons, unit and value side by side, tick chips, customers / processes as points);
 * the keys, rules, autosave and what is sent are unchanged.
 */
export function BasicInformationScreen() {
  const app = useMsme();
  const nav = useNavigation();
  const ui = useUi();
  const { certificationType: type, edit } = useRoute<{ certificationType: CertificationType; edit?: boolean }>().params;
  // Opened from Documents Upload to change it (2026-11-07): back there afterwards; the ESG checklist is already answered.
  const updatedText = useAppText('app.msme.basicInfo.updated');
  const utilizationNote = useAppText('app.msme.basicInfo.utilizationNote');
  const utilizationAboveCapacity = useAppText('app.msme.basicInfo.utilizationAboveCapacity');
  const next = () =>
    edit
      ? (nav.pop(), ui.toast(updatedText ? htmlToPlain(updatedText.html) : 'Basic Information updated.', { long: true }))
      : nav.replace('EsgChecklist', { certificationType: type });
  const capturer = useScreenCapture('toast');
  // 2026-12-29: the form as this application was paid with it: the details of each product on a new one, the form before it on others.
  const formKey = caseFormKey(MSME_BASIC_INFO, app.loginId, type);
  const refreshForm = () => app.forms.refresh(formKey, () => app.api.getFormDefinition(MSME_BASIC_INFO, app.loginId ? { zedId: app.loginId, certificationType: type } : undefined));
  const def = useBasicInfoForm(app, formKey);
  const productNote = useProductNote(productColumns(def));
  // 2026-12-20: the unit and value question's two boxes (Admin → Texts).
  const valueLabel = useBasicInfoText('value', 'Value');
  const unitLabel = useBasicInfoText('unit', 'Unit');
  const productTexts = {
    add: useBasicInfoText('product.add', 'Add product'),
    edit: useBasicInfoText('product.edit', 'Edit product'),
    delete: useBasicInfoText('product.delete', 'Delete product'),
    deleteTitle: useBasicInfoText('product.deleteTitle', 'Delete product'),
    deleteMessage: useBasicInfoText('product.deleteMessage', 'Delete this product?'),
    yes: useBasicInfoText('yes', 'Yes'),
    no: useBasicInfoText('no', 'No'),
    unnamed: useBasicInfoText('product.unnamed', 'Product without a name'),
  };

  // The details' basic information is created on first visit and edited in place, as before.
  const info: BasicInformation | null = useMemo(() => {
    const details = certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, type);
    if (!details) return null;
    if (details.basicInformation == null) details.basicInformation = newBasicInformation();
    return normalizeBasicInformation(details.basicInformation);
  }, [app.user, type]);

  const [errors, setErrors] = useState<Map<string, string>>(new Map());
  const [, rerender] = useState(0);
  const [productDialog, setProductDialog] = useState<{ row: ProductDetails | null } | null>(null);
  const [materialDialog, setMaterialDialog] = useState<{ row: RawMaterialDetails | null } | null>(null);
  const saveTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  // A newer definition is asked for when the screen opens online (the kept one is shown meanwhile).
  useEffect(() => {
    (async () => {
      if (!app.forms.isFromServer(formKey)) await app.forms.load([formKey]);
      if (!(await isNetworkAvailable())) return;
      // The first time, the unit waits for its own form, so that nothing is typed into another one.
      const first = !app.forms.isFromServer(formKey);
      if (first) ui.showLoading();
      try {
        await refreshForm();
      } finally {
        if (first) ui.hideLoading();
      }
    })().catch(() => undefined);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [app, formKey]);

  useEffect(
    () => () => {
      if (saveTimer.current) clearTimeout(saveTimer.current);
    },
    [],
  );

  if (!info) {
    nav.pop();
    return null;
  }

  /** Changes the draft and keeps it (typing is saved after a short pause). */
  const change = (apply: (b: BasicInformation) => void, key?: string | string[], immediate = false) => {
    apply(info);
    const keys = key == null ? [] : Array.isArray(key) ? key : [key];
    if (keys.some(k => errors.has(k))) {
      const e = new Map(errors);
      keys.forEach(k => e.delete(k));
      setErrors(e);
    }
    rerender(x => x + 1);
    if (saveTimer.current) clearTimeout(saveTimer.current);
    if (immediate) app.persist();
    else saveTimer.current = setTimeout(() => app.persist(), 500);
  };
  const setValue = (key: string, v: unknown) => change(b => ((b as unknown as Record<string, unknown>)[key] = v), key);
  const str = (key: string) => {
    const v = basicInfoValue(info, { key, custom: false });
    return typeof v === 'string' ? v : '';
  };

  const onProceed = async () => {
    // The utilization is in the capacity's unit (2026-11-07), also for an answer saved before the rule.
    if (info.monthlyManufacturingCapacityUnits && info.monthlyUtilizationUnits !== info.monthlyManufacturingCapacityUnits)
      info.monthlyUtilizationUnits = info.monthlyManufacturingCapacityUnits;
    // 2026-12-03: the utilization cannot be more than the capacity (wording in Admin → Texts).
    const e = validateBasicInformation(def, info, { utilizationAboveCapacity: utilizationAboveCapacity ? htmlToPlain(utilizationAboveCapacity.html) : undefined });
    setErrors(e);
    if (e.size > 0) {
      // The legacy toast; a rule other than "required" says what is wrong.
      const reason = [...e.values()].find(m => m !== REQUIRED);
      ui.toast(reason ?? DATA_ERROR, { long: true });
      return;
    }
    if (info.rawMaterialImported !== YES) info.rawMaterialsList = [];
    stampFormAnswers(def, info);
    if (saveTimer.current) clearTimeout(saveTimer.current);
    await app.persist();

    if (await isNetworkAvailable()) {
      ui.showLoading();
      let r;
      try {
        r = await submitBasicInformation(app, type, info);
      } catch (err) {
        // No answer from the server: kept and sent when the connection returns.
        if (isNetworkError(err)) await queueBasicInfo(app, type);
        r = { status: '0', errorMessage: err instanceof Error ? err.message : null };
      } finally {
        ui.hideLoading();
      }
      if (isSuccess(r)) {
        next();
        await app.persist();
      } else if (r.errorMessage) {
        ui.toast(r.errorMessage, { long: true });
        if (isAlreadySubmitted(r.errorMessage)) return nav.reset([{ name: 'Dashboard' }]);
        // The Admin changed the form since it was loaded: the new one is shown to be filled in again.
        if (isFormChangedRefusal(r.errorMessage)) await refreshForm();
      }
    } else {
      // Offline: as before the checklist opens; new, the basic information is queued for when the network returns.
      await queueBasicInfo(app, type);
      next();
      syncNow(app).catch(() => undefined);
    }
  };

  /** Sets an Admin field's answer (photos and entries are kept at once, as before). */
  const setCustom = (f: FormField, v: unknown) => change(b => (b.customAnswers = { ...(b.customAnswers ?? {}), [f.key]: v }), f.key, f.type === 'photo' || f.type === 'rows');
  /** New (2026-11-07): the utilization is in the capacity's unit: choosing the capacity unit sets both. */
  const setUnit = (key: string, v: string) => {
    if (key !== 'monthlyManufacturingCapacityUnits') return setValue(key, v);
    change(
      b => {
        b.monthlyManufacturingCapacityUnits = v;
        b.monthlyUtilizationUnits = v;
      },
      [key, 'monthlyUtilizationUnits'],
    );
  };
  const lockedNote = utilizationNote ? htmlToPlain(utilizationNote.html) : 'The utilization is in the same unit as the manufacturing capacity.';
  const unitTestId = (f: FormField) => (f.key === 'monthlyUtilizationUnits' ? 'util-units' : f.key === 'monthlyManufacturingCapacityUnits' ? 'capacity-units' : `field-${f.key}`);
  const valueTestId = (f: FormField) => (f.key === 'monthlyUtilizationValue' ? 'util-value' : f.key === 'monthlyManufacturingCapacityValue' ? 'capacity-value' : `field-${f.key}`);
  /** A unit drop-down's value: the utilization's shows the capacity's unit. */
  const unitValue = (f: FormField) => (f.custom ? asText(info.customAnswers?.[f.key]) : f.key === 'monthlyUtilizationUnits' ? str('monthlyManufacturingCapacityUnits') || str(f.key) : str(f.key));
  const unitSelect = (f: FormField, error: string | null | undefined, title: string | null | undefined) => (
    <Select
      items={f.options?.length ? f.options : f.custom ? optionsOf(f) : CAPACITY_UNITS}
      value={unitValue(f)}
      onChange={v => (f.custom ? setCustom(f, v) : setUnit(f.key, v))}
      title={title}
      locked={!f.custom && f.key === 'monthlyUtilizationUnits'}
      lockedNote={lockedNote}
      error={error}
      testID={unitTestId(f)}
    />
  );
  const optionsOf = (f: FormField) => (f.options?.length ? f.options : f.optionsSource === 'countries' ? countryNames() : []);

  /** 2026-12-29: a product on its own page; an existing one is replaced in place, a new one is added at the end. */
  const openProduct = (row: ProductDetails | null) => {
    const list = info.productDetailsList;
    const params: ProductScreenParams = {
      number: row ? list.findIndex(p => p.id === row.id) + 1 : list.length + 1,
      product: row ?? { id: randomUuid() },
      columns: productColumns(def),
      onSubmit: p =>
        change(b => (b.productDetailsList = b.productDetailsList.some(x => x.id === p.id) ? b.productDetailsList.map(x => (x.id === p.id ? p : x)) : [...b.productDetailsList, p]), 'productDetailsList', true),
    };
    nav.push('ProductDetails', params);
  };

  /** One question in its card: the number chip, the label (red * when required), the help and the control. */
  const renderField = (f: FormField, number: number) => {
    const error = errors.get(f.key);
    const base: Base = { label: f.label, required: f.required, error, help: f.help, heading: f.heading, number };
    // The shared controls print their own error: the label only turns red here.
    const wrapped: Base = { ...base, error: error != null ? '' : null };
    if (f.custom && f.type === 'rows') {
      // 2026-11-16: the Admin's repeating entries ("Add more"), photos captured as the Basic Information photos; numbered as ZED SA.
      return (
        <RowsFormField
          field={{ ...f, label: `${number}. ${plainFieldLabel(f.label)}` }}
          value={info.customAnswers?.[f.key]}
          onChange={v => setCustom(f, v)}
          error={error}
          capturer={capturer}
          store={app.photos}
          sourceOptions={src => (src === 'countries' ? countryNames() : [])}
        />
      );
    }
    if (f.custom) {
      const v = info.customAnswers?.[f.key];
      if (f.type === 'yesno') return <YesNoButtons {...base} value={typeof v === 'string' ? v : null} onChange={x => setCustom(f, x)} testID={`field-${f.key}`} />;
      if (f.type === 'checkboxes') return <CheckChips {...base} options={optionsOf(f)} value={asList(v)} onChange={x => setCustom(f, x)} testID={`field-${f.key}`} />;
      if (f.type === 'dropdown')
        return (
          <Labelled {...base}>
            <Select items={optionsOf(f)} value={asText(v)} onChange={x => setCustom(f, x)} title={f.label} error={error} testID={`field-${f.key}`} />
          </Labelled>
        );
      // 2026-12-09: an own photo field is captured as the Basic Information photos and kept at once, as the entries.
      return (
        <Labelled {...wrapped}>
          <CustomFormField
            field={{ ...f, help: null, heading: null }}
            label=""
            value={v}
            onChange={x => setCustom(f, x)}
            error={error}
            sourceOptions={src => (src === 'countries' ? countryNames() : [])}
            capturer={capturer}
            store={app.photos}
          />
        </Labelled>
      );
    }
    switch (f.key) {
      case 'assessorSelfie':
        return (
          <Labelled {...base}>
            <PhotosField
              photos={info.assessorSelfie ? [info.assessorSelfie] : []}
              maxPhotos={f.maxItems ?? 1}
              onChange={list => change(b => (b.assessorSelfie = list[0] ?? null), f.key, true)}
              capturer={capturer}
              store={app.photos}
              testID="selfie"
            />
          </Labelled>
        );
      case 'siteExteriorPhotos':
        return (
          <Labelled {...base}>
            <PhotosField
              photos={info.siteExteriorPhotos}
              maxPhotos={f.maxItems ?? 2}
              onChange={list => change(b => (b.siteExteriorPhotos = list), f.key, true)}
              capturer={capturer}
              store={app.photos}
              testID="site-photos"
            />
          </Labelled>
        );
      case 'auditsConducted':
      case 'rawMaterialImported':
        return (
          <YesNoButtons
            {...base}
            value={info[f.key] ?? null}
            onChange={v => change(b => (b[f.key as 'auditsConducted'] = v), f.key, true)}
            testID={f.key === 'auditsConducted' ? 'audits' : 'raw-imported'}
          />
        );
      case 'productDetailsList':
        if (isProductWise(def))
          return (
            <Labelled {...wrapped}>
              <ProductList
                rows={info.productDetailsList}
                noteOf={productNote}
                onAdd={() => openProduct(null)}
                onEdit={openProduct}
                onDelete={row => change(b => (b.productDetailsList = b.productDetailsList.filter(p => p.id !== row.id)), f.key, true)}
                look={PRODUCT_LOOK}
                texts={productTexts}
              />
            </Labelled>
          );
        return (
          <Labelled {...base}>
            <MultiRow
              rows={info.productDetailsList}
              rowText={p => p.productName ?? 'ProductDetails'}
              onAdd={() => setProductDialog({ row: null })}
              onEdit={row => setProductDialog({ row })}
              onDelete={row => change(b => (b.productDetailsList = b.productDetailsList.filter(p => p.id !== row.id)), f.key, true)}
              testID="products"
            />
          </Labelled>
        );
      case 'rawMaterialsList':
        return (
          <Labelled {...base}>
            <MultiRow
              rows={info.rawMaterialsList}
              rowText={m => m.rawMaterialName ?? 'RawMaterialDetails'}
              onAdd={() => setMaterialDialog({ row: null })}
              onEdit={row => setMaterialDialog({ row })}
              onDelete={row => change(b => (b.rawMaterialsList = b.rawMaterialsList.filter(m => m.id !== row.id)), f.key, true)}
              testID="raw-materials"
            />
          </Labelled>
        );
      case 'monthlyManufacturingCapacityUnits':
      case 'monthlyUtilizationUnits':
        // A unit whose value is not right after it (the Admin's order): its own card.
        return <Labelled {...base}>{unitSelect(f, error, f.label)}</Labelled>;
      case 'monthlyManufacturingCapacityValue':
      case 'monthlyUtilizationValue':
        return (
          <Labelled {...base}>
            <NumberBox value={str(f.key)} onChange={v => setValue(f.key, v)} error={error} testID={valueTestId(f)} />
          </Labelled>
        );
      case 'energySources':
        return (
          <CheckChips
            {...base}
            options={f.options?.length ? f.options : ENERGY_SOURCES}
            value={info.energySources}
            onChange={v => change(b => (b.energySources = v), f.key, true)}
            error={error === REQUIRED ? '' : error}
            testID="energy"
          />
        );
      case 'domesticCustomers':
      case 'internationalCustomers':
      case 'outsourcedProcesses':
        // 2026-12-20: as points, kept and sent as ZED SA keeps them ("• point" per line).
        return (
          <BulletList
            {...base}
            value={str(f.key)}
            onChange={v => setValue(f.key, v)}
            testID={{ domesticCustomers: 'domestic', internationalCustomers: 'international', outsourcedProcesses: 'outsourced' }[f.key]}
          />
        );
      default:
        // A standard field this build does not know: shown with the control of its type, sent in its property.
        return (
          <Labelled {...wrapped}>
            <CustomFormField field={{ ...f, help: null, heading: null }} label="" value={basicInfoValue(info, f)} onChange={v => setValue(f.key, v)} error={error} />
          </Labelled>
        );
    }
  };

  /** A unit drop-down and its value as one question: Value and Unit side by side, still two answers. */
  const renderPair = (unit: FormField, value: FormField, number: number) => {
    const unitError = errors.get(unit.key);
    const valueError = errors.get(value.key);
    const title = pairTitle(unit, value);
    const valueOf = value.custom ? asText(info.customAnswers?.[value.key]) : str(value.key);
    return (
      <Labelled
        label={title}
        required={unit.required || value.required}
        error={unitError != null || valueError != null ? '' : null}
        help={value.help ?? unit.help}
        number={number}
        testID={`pair-${value.key}`}>
        <View style={styles.pairRow}>
          <View style={styles.pairCol}>
            <Text style={styles.smallLabel}>{valueLabel}</Text>
            <NumberBox
              value={valueOf}
              onChange={v => (value.custom ? change(b => (b.customAnswers = { ...(b.customAnswers ?? {}), [value.key]: v }), value.key) : setValue(value.key, v))}
              decimal={value.type === 'decimal'}
              maxLength={value.custom ? value.maxLength : undefined}
              error={valueError}
              testID={valueTestId(value)}
            />
            {valueError ? <Text style={styles.pairError}>{valueError}</Text> : null}
          </View>
          <View style={styles.pairCol}>
            <Text style={styles.smallLabel}>{unitLabel}</Text>
            {unitSelect(unit, unitError, title)}
            {unitError ? <Text style={styles.pairError}>{unitError}</Text> : null}
          </View>
        </View>
      </Labelled>
    );
  };

  // The visible questions by section in the form's order, numbered 1, 2, … without gaps; a unit drop-down followed by its value is one card.
  const answeredOf = (f: FormField) => {
    const v = f.custom ? info.customAnswers?.[f.key] : f.key === 'monthlyUtilizationUnits' ? unitValue(f) : basicInfoValue(info, f);
    if (f.key === 'productDetailsList' && isProductWise(def)) return info.productDetailsList.length > 0 && info.productDetailsList.every(p => productNote(p) == null);
    return Array.isArray(v) ? v.length > 0 : v != null && String(v).trim() !== '';
  };
  const groups = [
    ...def.sections.map(s => ({ key: s.key, label: s.label, fields: def.fields.filter(f => f.section === s.key) })),
    // Fields of a section the definition does not list.
    { key: '', label: def.name, fields: def.fields.filter(f => !def.sections.some(s => s.key === f.section)) },
  ];
  let number = 0;
  const body: React.ReactNode[] = [];
  for (const g of groups) {
    const visible = g.fields.filter(f => isShown(def, info, f));
    if (visible.length === 0) continue;
    const cards: FormField[][] = [];
    for (let i = 0; i < visible.length; i++) {
      const f = visible[i]!;
      const nextField = visible[i + 1];
      if (nextField && isUnitValuePair(f, nextField)) {
        cards.push([f, nextField]);
        i++;
      } else cards.push([f]);
    }
    const requiredCards = cards.filter(c => c.some(f => f.required));
    const answered = requiredCards.filter(c => c.filter(f => f.required).every(answeredOf)).length;
    body.push(<SectionBand key={`band-${g.key}`} title={g.label || def.name} answered={answered} total={requiredCards.length} testID={`band-${g.key || 'other'}`} />);
    for (const c of cards) {
      number++;
      const f = c[0]!;
      body.push(
        <QuestionCard key={f.key} error={c.some(x => errors.has(x.key))} testID={`card-${f.key}`}>
          {c.length === 2 ? renderPair(f, c[1]!, number) : renderField(f, number)}
        </QuestionCard>,
      );
    }
  }

  const columnsOf = (key: string) => def.fields.find(x => x.key === key)?.columns ?? undefined;

  return (
    <ScreenFrame title={certificationLabel(type)} backBar={{ zedId: app.user?.MsmeDetails?.ZedId, onBack: () => nav.pop() }} testID="basic-information">
      <ScrollView keyboardShouldPersistTaps="handled" style={styles.page} contentContainerStyle={styles.content}>
        {body}
        <ZedButton title="Proceed" small onPress={onProceed} style={styles.proceed} testID="basic-proceed" />
      </ScrollView>
      {productDialog ? (
        <ProductDialog
          product={productDialog.row}
          columns={columnsOf('productDetailsList')}
          onClose={() => setProductDialog(null)}
          onSubmit={p =>
            // MultiRowHelper.addRow: an existing id is replaced in place, a new one is appended.
            change(
              b => (b.productDetailsList = b.productDetailsList.some(x => x.id === p.id) ? b.productDetailsList.map(x => (x.id === p.id ? p : x)) : [...b.productDetailsList, p]),
              'productDetailsList',
              true,
            )
          }
        />
      ) : null}
      {materialDialog ? (
        <RawMaterialDialog
          material={materialDialog.row}
          columns={columnsOf('rawMaterialsList')}
          onClose={() => setMaterialDialog(null)}
          onSubmit={m =>
            change(
              b => (b.rawMaterialsList = b.rawMaterialsList.some(x => x.id === m.id) ? b.rawMaterialsList.map(x => (x.id === m.id ? m : x)) : [...b.rawMaterialsList, m]),
              'rawMaterialsList',
              true,
            )
          }
        />
      ) : null}
    </ScreenFrame>
  );
}

/** The product list in this app's colours. */
const PRODUCT_LOOK = { button: BI.chipText, edit: BI.chipText, editBackground: BI.chip, text: BI.text, border: BI.border };

const asText = (v: unknown) => (v == null ? '' : Array.isArray(v) ? v.join(', ') : String(v));
const asList = (v: unknown): string[] => (Array.isArray(v) ? v.map(String) : typeof v === 'string' && v ? v.split(', ') : []);

const styles = StyleSheet.create({
  page: { backgroundColor: BI.page },
  content: { paddingTop: 12, paddingBottom: 16 },
  proceed: { marginHorizontal: 14 },
  pairRow: { flexDirection: 'row', gap: 10 },
  pairCol: { flex: 1 },
  smallLabel: { fontSize: 11, fontWeight: '600', color: BI.muted, marginBottom: 5 },
  pairError: { color: BI.error, fontSize: 12, marginTop: 4 },
});
