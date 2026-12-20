import React, { useEffect, useState } from 'react';
import { Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import {
  colors,
  dimens,
  errorOf,
  Icon,
  isNetworkAvailable,
  isNetworkError,
  isSuccess,
  PhotosField,
  CustomFormField,
  FieldHelp,
  checkAnswer,
  isAnswered,
  REQUIRED,
  ScreenFrame,
  sharedIcons,
  shapes,
  StaticText,
  TextField,
  textStyles,
  UNKNOWN_ERROR,
  useNavigation,
  useRoute,
  useUi,
  valueOrNull,
  ZedButton,
  type BaseServiceResponse,
  HtmlText,
  useAppText,
} from '@zed/shared';
import { icons } from '../assets/icons';
import { useMsme } from '../app/context';
import { useScreenCapture } from '../components/capture';
import { MSME_BASIC_INFO } from '../forms';
import { NcStatusChip, ncCheckpoints, ParameterBlock, RequirementCard, requirementNo, ViewNcRow } from '../components/RequirementCard';
import { RequirementVideoButton } from '../components/RequirementVideoButton';
import { NcHelpCheckpoints, NcHelpHeader, useNcHelp, useNcHelpActions } from '../components/NcHelp';
import {
  elementNo,
  normalizeNcDetails,
  requirementStatus,
  setNcDetails,
  Status,
  updateMsmeSurveillanceStatus,
  type CertificationDetails,
  type CertificationType,
  type NcDetails,
  type NcFormField,
  type ProductDetailsNc,
  ncFieldValue,
  type Requirement,
  certificationLabel,
} from '../models';
import { queueNcProduct, queueNcRequirement, queueNcSitePhotos } from '../sync/queue';
import { certification, submitNcProduct, submitNcRequirement, submitNcSitePhotos } from '../sync/submissions';

const FINAL_SUBMIT_DONE = 'Final Submit Done';
const QUEUED = 'Saved on the phone. It will be sent when the connection returns.';

/**
 * The NCs of the desktop assessment and, with `isSurveillance` (the "Surveillance Assessment" option at surveillance
 * status "3"), those of a surveillance round: their statuses come from the surveillance host's GetMsmeStatus and are kept
 * apart (msmeSurveillanceStatus, with their own NC details on the phone), and the details, replies and close go to
 * `surveillancemobileapi/msme/` (api.ts; SurveillanceMsmeController on the V4 server), queued apart when offline.
 */
type NcParams = { certificationType: CertificationType; isSurveillance?: boolean };

function useNcContext() {
  const app = useMsme();
  const { certificationType: type, isSurveillance } = useRoute<NcParams & Record<string, unknown>>().params;
  const surveillance = isSurveillance === true;
  const details = certification(app, type, surveillance);
  return { app, type, surveillance, details };
}

/** The legacy fragments of this activity show the level's title in the header and keep the activity's back bar. */
function NcFrame({ title, children, testID }: { title: string; children: React.ReactNode; testID?: string }) {
  const app = useMsme();
  const nav = useNavigation();
  return (
    <ScreenFrame title={title} backBar={{ zedId: app.user?.MsmeDetails?.ZedId, onBack: () => nav.pop() }} testID={testID}>
      {children}
    </ScreenFrame>
  );
}

// ---------------------------------------------------------------------------------------------- NonConformancesActivity

export function NonConformancesScreen() {
  const { app, type, surveillance, details } = useNcContext();
  const nav = useNavigation();
  const ui = useUi();
  const [ready, setReady] = useState(!surveillance);
  const whatIsNc = useAppText('app.msme.nc.whatIsNc');

  // handleSurveillanceFlow: the surveillance round's statuses come from the surveillance host's GetMsmeStatus first.
  useEffect(() => {
    if (!surveillance || !app.loginId) return;
    (async () => {
      ui.showLoading();
      try {
        const s = await app.api.getMsmeStatus(app.loginId!, true);
        if (isSuccess(s) && app.user?.MsmeDetails) {
          updateMsmeSurveillanceStatus(app.user.MsmeDetails, s);
          await app.persist();
          setReady(true);
        } else {
          ui.toast(UNKNOWN_ERROR, { long: true });
          nav.pop();
        }
      } catch (e) {
        // New: without a connection the statuses kept from the last visit are shown, so replies can be made and queued.
        if (isNetworkError(e) && app.user?.MsmeDetails?.msmeSurveillanceStatus) {
          setReady(true);
        } else {
          ui.toast(UNKNOWN_ERROR, { long: true });
          nav.pop();
        }
      } finally {
        ui.hideLoading();
      }
    })();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const openNc = () => {
    if (details?.activeNcDetails != null) nav.push('NcDetails', { certificationType: type, isSurveillance: surveillance });
  };

  const onNcClicked = async (ncStatus: number, ncCount: number, stored: NcDetails | null | undefined) => {
    if (ncStatus === 1) {
      if (stored == null) {
        if (!app.loginId) return;
        ui.showLoading();
        let r: NcDetails;
        try {
          r = await app.api.getNcDetails(app.loginId, type, ncCount, surveillance);
        } catch (e) {
          r = { status: '0', errorMessage: e instanceof Error ? e.message : null };
        } finally {
          ui.hideLoading();
        }
        if (isSuccess(r) && details) {
          setNcDetails(details, normalizeNcDetails(r));
          await app.persist();
          openNc();
        } else {
          ui.toast(r.errorMessage ?? UNKNOWN_ERROR, { long: true });
        }
      } else {
        openNc();
      }
    } else if (ncStatus === 2) {
      ui.snackbar(FINAL_SUBMIT_DONE);
    }
  };

  const rows: Array<{ n: number; status: number; text?: string | null; stored?: NcDetails | null }> = details && ready
    ? [
        { n: 1, status: details.nc1Status, text: details.nc1StatusText, stored: details.ncOneDetails },
        { n: 2, status: details.nc2Status, text: details.nc2StatusText, stored: details.ncTwoDetails },
        { n: 3, status: details.nc3Status, text: details.nc3StatusText, stored: details.ncThreeDetails },
        { n: 4, status: details.nc4Status, text: details.nc4StatusText, stored: details.ncFourDetails },
        { n: 5, status: details.nc5Status, text: details.nc5StatusText, stored: details.ncFiveDetails },
      ]
    : [];

  return (
    <NcFrame title={surveillance ? 'Non-Conformances(Surveillance)' : 'Non-Conformances'} testID="non-conformances">
      <ScrollView>
        <View style={{ margin: dimens.padding2 }}>
          <View style={[shapes.greyOutlineRectangle, { margin: dimens.padding3 }]}>
            {rows.map((row, i) =>
                row.status > 0 ? (
                  <Pressable key={row.n} onPress={() => onNcClicked(row.status, row.n, row.stored)} testID={`nc-${row.n}`}>
                    <View style={styles.ncRow}>
                      <View style={{ flex: 1 }}>
                        <Text style={styles.ncCount}>{`Non-conformance ${row.n}`}</Text>
                        <Text style={styles.ncStatus}>{row.text ?? ''}</Text>
                      </View>
                      <Icon icon={sharedIcons.ic_forward_arrow} />
                    </View>
                    {/* the divider is hidden when the next NC is not active */}
                    {(rows[i + 1]?.status ?? 1) > 0 && row.n < 5 ? <View style={styles.divider} /> : row.n === 5 ? <View style={styles.divider} /> : null}
                  </Pressable>
                ) : null,
              )}
          </View>
          <View style={[shapes.greyRectangle, { margin: dimens.padding3, padding: dimens.padding2 }]}>
            {whatIsNc ? <HtmlText html={whatIsNc.html} style={styles.whatIsNc} paragraphGap={14} testID="what-is-nc" /> : null}
            <Legend icon={icons.nc_to_start} text="Yet to start" />
            <Legend icon={icons.nc_in_progress} text="In Progress" />
            <Legend icon={icons.nc_completed} text="Completed" />
          </View>
        </View>
      </ScrollView>
    </NcFrame>
  );
}

function Legend({ icon, text }: { icon: typeof icons.nc_to_start; text: string }) {
  return (
    <View style={styles.legend}>
      <Icon icon={icon} />
      <Text style={{ marginLeft: dimens.padding2, fontSize: dimens.textSize, color: colors.black }}>{text}</Text>
    </View>
  );
}

// ---------------------------------------------------------------------------------------------- NonConformanceFragment

export function NcDetailsScreen() {
  const { app, type, surveillance, details } = useNcContext();
  const nav = useNavigation();
  const ui = useUi();
  const nc = details?.activeNcDetails ?? null;
  if (!nc) return <NcFrame title={certificationLabel(type)}>{null}</NcFrame>;

  let anyUnsubmitted = false;
  const sections: React.ReactNode[] = [];
  if (nc.siteExteriorPhotoData != null) {
    if (!nc.sitePhotosSubmitted) anyUnsubmitted = true;
    sections.push(
      <NcRow key="site" title="Site Exterior Photos">
        <NcOption label="Site Exterior Photos" submitted={!!nc.sitePhotosSubmitted} onPress={() => nav.push('NcSitePhotos', { certificationType: type, isSurveillance: surveillance })} testID="nc-site" />
      </NcRow>,
    );
  }
  if (nc.formFields && nc.formFields.length > 0) {
    sections.push(
      <NcRow key="fields" title="Basic Information">
        {nc.formFields.map(f => {
          if (!f.answered) anyUnsubmitted = true;
          return (
            <NcOption
              key={`${f.form}/${f.key}`}
              label={f.label}
              submitted={f.answered}
              onPress={() => nav.push('NcFormField', { certificationType: type, isSurveillance: surveillance, form: f.form, fieldKey: f.key })}
              testID={`nc-field-${f.key}`}
            />
          );
        })}
      </NcRow>,
    );
  }
  if (nc.products && nc.products.length > 0) {
    sections.push(
      <NcRow key="products" title="Products">
        {nc.products.map((p, i) => {
          if (p.status !== Status.SUBMITTED) anyUnsubmitted = true;
          return (
            <NcOption
              key={i}
              label={p.productName ?? ''}
              submitted={p.status === Status.SUBMITTED}
              onPress={() => nav.push('NcProduct', { certificationType: type, isSurveillance: surveillance, index: i })}
              testID={`nc-product-${i}`}
            />
          );
        })}
      </NcRow>,
    );
  }
  for (const element of nc.parameters ?? []) {
    // 2026-12-03: the parameter's number on screen (its "Shown as", else its code); display only.
    const major = elementNo(element);
    sections.push(
      <View key={`e${element.id}`} style={styles.parameter}>
        <ParameterBlock title={`${major}. ${element.label}`}>
          {/* 2026-12-20 (approved design): each requirement with an NC once, its number, name and Open / Submitted, only the
              checkpoints the round raised (all of them when that is not known), and "View NC" to answer it. */}
          {(element.requirements ?? []).map((r, i) => {
            const submitted = requirementStatus(r) === Status.SUBMITTED;
            if (!submitted) anyUnsubmitted = true;
            return (
              <RequirementCard
                key={r.id}
                no={requirementNo(major, r.code, i)}
                name={r.label}
                checkpoints={ncCheckpoints(r.options)}
                tone="amber"
                headRight={
                  <>
                    <NcStatusChip submitted={submitted} />
                    <RequirementVideoButton url={r.videoUrl} code={r.code} />
                  </>
                }
                footer={
                  <ViewNcRow
                    onPress={() =>
                      nav.push('NcRequirement', {
                        certificationType: type,
                        isSurveillance: surveillance,
                        requirementId: r.id,
                        elementName: element.label ?? '',
                        elementCode: major,
                        // 2026-12-04: the parameter's own code, to find the requirement's help (Msme/AppNcHelp).
                        sectionCode: element.code,
                      })
                    }
                    testID={`nc-requirement-${r.id}`}
                  />
                }
                testID={`nc-card-${r.id}`}
              />
            );
          })}
        </ParameterBlock>
      </View>,
    );
  }

  const closeNc = async () => {
    if (!app.loginId) return;
    ui.showLoading();
    let r: BaseServiceResponse;
    try {
      r = await app.api.finalSubmit(app.loginId, type, surveillance);
    } catch (e) {
      r = { status: '0', errorMessage: e instanceof Error ? e.message : null };
    } finally {
      ui.hideLoading();
    }
    if (isSuccess(r)) {
      if (details) details.activeNcDetails = null;
      await app.persist();
      ui.toast('Closed successfully', { long: true });
      nav.reset([{ name: 'Dashboard' }]);
    } else {
      ui.toast(r.errorMessage ?? UNKNOWN_ERROR, { long: true });
    }
  };

  return (
    <NcFrame title={certificationLabel(type)} testID="nc-details">
      <ScrollView>
        <View style={{ padding: dimens.padding2 }}>
          <View style={{ margin: dimens.padding1 }}>{sections}</View>
          {!anyUnsubmitted ? <ZedButton title="Close Non-Conformance" onPress={closeNc} testID="nc-close" /> : null}
        </View>
      </ScrollView>
    </NcFrame>
  );
}

function NcRow({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <View style={[shapes.greyOutlineRectangle, { margin: dimens.padding2, padding: dimens.padding2 }]}>
      <Text style={textStyles.subheadingDark}>{title}</Text>
      {children}
    </View>
  );
}

function NcOption({ label, submitted, onPress, testID }: { label: string; submitted: boolean; onPress: () => void; testID?: string }) {
  return (
    <Pressable style={styles.option} onPress={onPress} testID={testID}>
      <Icon icon={submitted ? icons.nc_completed : icons.nc_to_start} />
      <Text style={styles.optionText}>{label}</Text>
      <Icon icon={icons.ic_forward_arrow} />
    </Pressable>
  );
}

// ---------------------------------------------------------------------------------------------- NC forms

/** Online: sent now, as before. Offline (or no answer): kept, queued and sent when the connection returns. */
async function sendOrQueue(
  ui: ReturnType<typeof useUi>,
  send: () => Promise<BaseServiceResponse>,
  queue: () => Promise<unknown>,
): Promise<'sent' | 'queued' | 'failed'> {
  if (!(await isNetworkAvailable())) {
    await queue();
    ui.toast(QUEUED, { long: true });
    return 'queued';
  }
  ui.showLoading();
  let r: BaseServiceResponse;
  try {
    r = await send();
  } catch (e) {
    if (isNetworkError(e)) {
      await queue();
      ui.hideLoading();
      ui.toast(QUEUED, { long: true });
      return 'queued';
    }
    r = { status: '0', errorMessage: e instanceof Error ? e.message : null };
  } finally {
    ui.hideLoading();
  }
  if (isSuccess(r)) return 'sent';
  ui.toast(r.errorMessage ?? UNKNOWN_ERROR, { long: true });
  return 'failed';
}

function NcFormFrame({ title, children, testID }: { title: string; children: React.ReactNode; testID?: string }) {
  const { type } = useNcContext();
  return (
    <NcFrame title={certificationLabel(type)} testID={testID}>
      <ScrollView keyboardShouldPersistTaps="handled">
        <View style={{ margin: dimens.padding2, padding: dimens.padding1 }}>
          <Text style={textStyles.subheading}>{title}</Text>
          {children}
        </View>
      </ScrollView>
    </NcFrame>
  );
}

/** NcSitePhotosFragment */
export function NcSitePhotosScreen() {
  const { app, type, surveillance, details } = useNcContext();
  const nav = useNavigation();
  const ui = useUi();
  const capturer = useScreenCapture('toast');
  const nc = details?.activeNcDetails;
  // 2026-12-18 (settings review): the Admin's limit of the Site Exterior Photos (App Forms, 1-5), as on Basic Information; 2 before.
  const sitePhotosField = app.forms.get(MSME_BASIC_INFO).fields.find(f => f.key === 'siteExteriorPhotos');
  const [remarks, setRemarks] = useState(nc?.msmeRemarksSitePhoto ?? '');
  const [error, setError] = useState<string | undefined>();
  const [, rerender] = useState(0);
  if (!nc) return null;

  const submit = async () => {
    const value = valueOrNull(remarks);
    nc.msmeRemarksSitePhoto = value;
    if (value == null) return setError(REQUIRED);
    if (!nc.siteExteriorPhotoData || nc.siteExteriorPhotoData.length === 0) return ui.snackbar('Please capture Site Exterior Photos');
    await app.persist();
    const outcome = await sendOrQueue(
      ui,
      () => submitNcSitePhotos(app, type, surveillance),
      () => queueNcSitePhotos(app, type, surveillance),
    );
    if (outcome === 'sent') ui.toast('Site photos submitted successfully', { long: true });
    if (outcome !== 'failed') nav.pop();
  };

  return (
    <NcFormFrame title="Site Exterior Photos" testID="nc-site-photos">
      <StaticText label="Assessor Remarks" value={nc.assessorRemarksSite ?? ''} onViewMore={t => ui.alert('Assessor Remarks', t, [{ text: 'OK' }], false)} />
      <TextField label="MSME Remarks" value={remarks} onChange={v => (setRemarks(v), setError(undefined))} multiline error={error} testID="nc-remarks" />
      <PhotosField
        label={sitePhotosField?.label ?? 'Site Exterior Photos'}
        photos={nc.siteExteriorPhotoData ?? []}
        maxPhotos={sitePhotosField?.maxItems ?? 2}
        onChange={list => {
          nc.siteExteriorPhotoData = list;
          rerender(x => x + 1);
          app.persist();
        }}
        capturer={capturer}
        store={app.photos}
        testID="nc-site-photo"
      />
      <ZedButton title="Submit" small onPress={submit} testID="nc-submit" />
    </NcFormFrame>
  );
}

/**
 * An NC on a Basic Information field the Admin marked "Validation required": the assessor's remark, the answer found not
 * valid, and the field to enter again (sent at once; it needs the connection). The assessor checks it in the next round.
 */
export function NcFormFieldScreen() {
  const { app, type, details } = useNcContext();
  const nav = useNavigation();
  const ui = useUi();
  const { form, fieldKey } = useRoute<{ form: string; fieldKey: string }>().params;
  const item: NcFormField | undefined = details?.activeNcDetails?.formFields?.find(f => f.form === form && f.key === fieldKey);
  const [value, setValue] = useState<unknown>(item ? ncFieldValue(item) : null);
  const [error, setError] = useState<string | undefined>();
  if (!item) return null;
  const field = { key: item.key, label: item.label, type: item.type, required: true, custom: true, section: '', order: 0, options: item.options ?? null };

  const submit = async () => {
    if (!isAnswered(value)) return setError(REQUIRED);
    const invalid = checkAnswer(field, value);
    if (invalid) return setError(invalid);
    if (!app.loginId) return;
    if (!(await isNetworkAvailable())) return ui.snackbar('Please connect to the internet to submit this answer.');
    ui.showLoading();
    let r: BaseServiceResponse;
    try {
      r = await app.api.submitNcFormField(app.loginId, type, item.form, item.key, value);
    } catch (e) {
      r = { status: '0', errorMessage: e instanceof Error ? e.message : null };
    } finally {
      ui.hideLoading();
    }
    if (!isSuccess(r)) return ui.toast(r.errorMessage ?? UNKNOWN_ERROR, { long: true });
    item.answered = true;
    item.value = Array.isArray(value) ? JSON.stringify(value) : String(value);
    await app.persist();
    ui.toast('Answer submitted successfully', { long: true });
    nav.pop();
  };

  return (
    <NcFormFrame title={item.label} testID="nc-field">
      <StaticText label="Assessor Remarks" value={item.assessorRemarks ?? ''} onViewMore={t => ui.alert('Assessor Remarks', t, [{ text: 'OK' }], false)} />
      <StaticText label="Your earlier answer" value={item.previousValue ?? ''} onViewMore={t => ui.alert('Your earlier answer', t, [{ text: 'OK' }], false)} />
      <CustomFormField field={field} value={value} onChange={v => (setValue(v), setError(undefined))} error={error} label="New answer" testID="nc-field-input" />
      <FieldHelp text={item.help} />
      <ZedButton title="Submit" small onPress={submit} testID="nc-submit" />
    </NcFormFrame>
  );
}

/** NcProductFragment */
export function NcProductScreen() {
  const { app, type, surveillance, details } = useNcContext();
  const nav = useNavigation();
  const ui = useUi();
  const capturer = useScreenCapture('toast');
  const index = useRoute<{ index: number }>().params.index;
  const product: ProductDetailsNc | undefined = details?.activeNcDetails?.products?.[index];
  const [remarks, setRemarks] = useState(product?.msmeRemarks ?? '');
  const [error, setError] = useState<string | undefined>();
  const [, rerender] = useState(0);
  if (!product) return null;

  const submit = async () => {
    const value = valueOrNull(remarks);
    product.msmeRemarks = value;
    if (value == null) return setError(REQUIRED);
    if (product.productPhoto == null || product.productDescriptionPhoto == null) return ui.snackbar('Please capture required photos');
    product.status = Status.COMPLETED;
    await app.persist();
    const outcome = await sendOrQueue(
      ui,
      () => submitNcProduct(app, type, product, surveillance),
      () => queueNcProduct(app, type, index, product.productName ?? '', surveillance),
    );
    if (outcome === 'sent') ui.toast('Product submitted successfully', { long: true });
    if (outcome !== 'failed') nav.pop();
  };

  return (
    <NcFormFrame title="Products" testID="nc-product">
      <StaticText label="Assessor Remarks" value={product.assessorRemarks ?? ''} onViewMore={t => ui.alert('Assessor Remarks', t, [{ text: 'OK' }], false)} />
      <TextField label="MSME Remarks" value={remarks} onChange={v => (setRemarks(v), setError(undefined))} multiline error={error} testID="nc-remarks" />
      <PhotosField
        label="Product Photos"
        photos={product.productPhoto ? [product.productPhoto] : []}
        onChange={list => {
          product.productPhoto = list[0] ?? null;
          rerender(x => x + 1);
          app.persist();
        }}
        capturer={capturer}
        store={app.photos}
        testID="nc-product-photo"
      />
      <PhotosField
        label="Product Label/Description Photos"
        photos={product.productDescriptionPhoto ? [product.productDescriptionPhoto] : []}
        allowPick
        onChange={list => {
          product.productDescriptionPhoto = list[0] ?? null;
          rerender(x => x + 1);
          app.persist();
        }}
        capturer={capturer}
        store={app.photos}
        testID="nc-product-description"
      />
      <ZedButton title="Submit" small onPress={submit} testID="nc-submit" />
    </NcFormFrame>
  );
}

/** NcRequirementFragment */
export function NcRequirementScreen() {
  const { app, type, surveillance, details } = useNcContext();
  const nav = useNavigation();
  const ui = useUi();
  const capturer = useScreenCapture('toast');
  const { requirementId, elementName, elementCode, sectionCode } = useRoute<{ requirementId: string; elementName: string; elementCode: string; sectionCode?: string }>().params;
  const element = details?.activeNcDetails?.parameters?.find(e => (e.requirements ?? []).some(r => r.id === requirementId));
  const requirement: Requirement | undefined = element?.requirements?.find(r => r.id === requirementId);
  const [remarks, setRemarks] = useState(requirement?.msmeRemarks ?? '');
  const [error, setError] = useState<string | undefined>();
  const [, rerender] = useState(0);
  // 2026-12-04: the help on this NC (video at the top, the No / Partial checkpoints' remark, what to do and templates); not for
  // Bronze, whose NC screen stays as it was (the options' video link).
  const withHelp = !/^bronze/i.test(type);
  const help = useNcHelp(app, type, surveillance, sectionCode ?? element?.code, requirement?.code);
  const helpActions = useNcHelpActions(app, type, surveillance, `${elementCode}. ${elementName}`, help, withHelp ? requirement?.videoUrl : null);
  if (!requirement) return null;

  const submit = async () => {
    const value = valueOrNull(remarks);
    requirement.msmeRemarks = value;
    if (value == null) return setError(REQUIRED);
    if (!requirement.photos || requirement.photos.length === 0) return ui.snackbar('Please capture required photos');
    requirement.status = Status.COMPLETED;
    await app.persist();
    const outcome = await sendOrQueue(
      ui,
      () => submitNcRequirement(app, type, requirement, surveillance),
      () => queueNcRequirement(app, type, requirement.id, `${elementCode}. ${elementName}`, surveillance),
    );
    // The legacy view model posted the requirement's answer to the product observer: same message.
    if (outcome === 'sent') ui.toast('Product submitted successfully', { long: true });
    if (outcome !== 'failed') nav.pop();
  };

  return (
    <NcFormFrame title={`${elementCode}. ${elementName}`} testID="nc-requirement">
      {/* 2026-12-20 (approved design): the requirement at the top, its number and name, only the checkpoints the round raised
          (all when not known). With the help, the video plays from its button below (inside the app), not from this link. */}
      <RequirementCard
        no={requirementNo(elementCode, requirement.code, Math.max(0, element?.requirements?.indexOf(requirement) ?? 0))}
        name={requirement.label}
        checkpoints={ncCheckpoints(requirement.options)}
        tone="amber"
        headRight={<RequirementVideoButton url={withHelp ? null : requirement.videoUrl} code={requirement.code} />}
        style={styles.requirementCard}
        testID="nc-requirement-card"
      />
      <NcHelpHeader help={help} video={helpActions.video} onPlay={helpActions.play} hideName={!!requirement.label?.trim()} />
      <StaticText label="Assessor Remarks" value={requirement.assessorRemarks ?? ''} onViewMore={t => ui.alert('Assessor Remarks', t, [{ text: 'OK' }], false)} />
      <NcHelpCheckpoints help={help} onDownload={helpActions.download} />
      <TextField label="MSME Remarks" value={remarks} onChange={v => (setRemarks(v), setError(undefined))} multiline error={error} testID="nc-remarks" />
      <PhotosField
        label="Photos"
        photos={requirement.photos ?? []}
        maxPhotos={5}
        onChange={list => {
          // 2026-12-15: also when the last photo is deleted (the list was kept then, with the deleted photo in it).
          requirement.photos = list;
          rerender(x => x + 1);
          app.persist();
        }}
        capturer={capturer}
        store={app.photos}
        testID="nc-requirement-photos"
      />
      <ZedButton title="Submit" small onPress={submit} testID="nc-submit" />
    </NcFormFrame>
  );
}

export type { CertificationDetails };
export { errorOf };

const styles = StyleSheet.create({
  ncRow: { flexDirection: 'row', alignItems: 'center', paddingRight: dimens.padding2 },
  ncCount: { padding: dimens.padding3, color: colors.ncRed, fontSize: dimens.textSize2, fontWeight: 'bold' },
  ncStatus: { paddingHorizontal: dimens.padding3, paddingBottom: dimens.padding3, fontSize: dimens.textSize, color: colors.black },
  divider: { height: 1, backgroundColor: colors.progressBarColor },
  whatIsNc: { textAlign: 'center', padding: dimens.padding2, fontSize: dimens.textSize, color: colors.black },
  legend: { flexDirection: 'row', alignItems: 'center', padding: dimens.padding3 },
  parameter: { marginHorizontal: dimens.padding2 },
  requirementCard: { marginTop: dimens.padding2 },
  option: { flexDirection: 'row', alignItems: 'center', margin: dimens.padding2, backgroundColor: colors.lightGrey2, borderRadius: 5, padding: dimens.padding2 },
  optionText: { flex: 1, marginHorizontal: dimens.padding2, fontSize: dimens.textSize, color: colors.black },
});
