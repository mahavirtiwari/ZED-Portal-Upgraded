import React, { useCallback, useEffect, useRef, useState } from 'react';
import { Image, Pressable, StyleSheet, Text, View } from 'react-native';
import { isSuccess, NUMERIC_MAX_LENGTH, numericFilter, PhotosField, useBackHandler, useNavigation, useUi, zedDevice, type Capturer, type PhotoData } from '@zed/shared';
import { useSa } from '../app/context';
import type { SaApp } from '../app/SaApp';
import { useT, type T } from '../content/texts';
import { failureMessage, finalSubmitTechnologyUpgradation, refusalMessage, technologyUpgradationSubmitted } from '../flows/submissions';
import { useSaPhotoCapture } from '../photo/capture';
import { showFailureWithRetry, shownError } from './common';
import {
  hasVerificationData,
  isAccepted,
  NO,
  shouldAskForAttachments,
  tu,
  twoDecimals,
  validateVerificationData,
  YES,
  type CertificationDetails,
  type ConsultantPhoto,
  type FinancialAssistanceDetailsResponse,
  type FinancialAssistanceDocument,
  type TechnologyDetails,
} from '../models';
import { Badge, C, Card, Field, HeroHeader, Page, SectionLabel, useBottomInset, z, ZButton, ZIcon, ZScroll } from '../ui/zed';

/** TechnologyDetails' getters: label and value when the value is there. */
function technologyRows(x: TechnologyDetails, t: T): Array<[string, string]> {
  const rows: Array<[string, string | null | undefined]> = [
    [t('tu.details.manufacturer'), x.NameOfTheManufaturer],
    [t('tu.details.model'), x.MakeOrModelName],
    [t('tu.details.purchaseDate'), x.DateOfPurchase],
    [t('tu.details.supplier'), x.AgencyOrSupplier],
    [t('tu.details.invoiceNo'), x.InvoiceNo],
    [t('tu.details.invoiceDate'), x.InvoiceBillDate],
  ];
  return rows.filter((r): r is [string, string] => r[1] != null);
}

/** A read-only detail: label above the value, an edit icon when it can be changed. */
function ReadOnlyField({ label, value, onEdit, last, testID }: { label: string; value: string; onEdit?: () => void; last?: boolean; testID?: string }) {
  const t = useT();
  return (
    <View style={[styles.detail, !last && styles.detailDivider]} testID={testID}>
      <View style={styles.flex}>
        <Text style={styles.detailLabel}>{label}</Text>
        <Text style={styles.detailValue} testID={testID ? `${testID}-value` : undefined}>
          {value}
        </Text>
      </View>
      {onEdit ? (
        <Pressable onPress={onEdit} hitSlop={8} style={styles.editIcon} accessibilityLabel={t('tu.details.editButton')} testID={testID ? `${testID}-edit` : undefined}>
          <ZIcon name="edit" size={20} color={C.primaryDark} />
        </Pressable>
      ) : null}
    </View>
  );
}

/**
 * TechnologyUpgradationActivity (fourth milestone, the DFO's verification): the unit's application from the
 * consultancy web site, its technologies (each verified on its own page), the certificate and cancelled cheque, the
 * summary, and the final submission (accept or reject).
 */
export function TechnologyUpgradationScreen() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  const d = app.details!;
  const cert = d.certificationType ?? '';
  const [data, setData] = useState<FinancialAssistanceDetailsResponse | null>(null);
  // 2026-12-04 (audit M6): why the application could not be read (shown with Retry instead of a bare page).
  const [loadError, setLoadError] = useState<string | null>(null);
  const [selected, setSelected] = useState<TechnologyDetails | null>(null);
  const [, rerender] = useState(0);
  const refresh = () => rerender(x => x + 1);
  const submitting = useRef(false);

  const load = useCallback(async () => {
    setLoadError(null);
    ui.showLoading();
    try {
      const r = await app.api.financialAssistanceDetails(app.zedId);
      // A refusal ({status:"0", errorMessage}) is not the application's tables.
      const refusal = r && typeof r === 'object' && 'status' in r && String((r as { status?: unknown }).status) !== '1' ? (r as { errorMessage?: string | null }) : null;
      if (!r || refusal) setLoadError(refusal?.errorMessage?.trim() ? refusal.errorMessage! : t('tu.loadFailed'));
      else setData(r);
    } catch (e) {
      setLoadError(failureMessage(e, t));
    } finally {
      ui.hideLoading();
    }
  }, [app, ui, t]);

  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const goBack = () => {
    if (selected) {
      setSelected(null);
    } else {
      ui.alert(t('tu.leave.title'), t('tu.leave.text'), [
        { text: t('common.yes'), onPress: () => nav.pop() },
        { text: t('common.no'), style: 'cancel' },
      ]);
    }
  };
  useBackHandler(() => {
    goBack();
    return true;
  });

  const header = <HeroHeader title={selected ? t('tu.details.title') : t('tu.title')} subtitle={app.zedId} onBack={goBack} />;
  if (!data) {
    return (
      <Page testID="technology-upgradation">
        {header}
        {loadError ? (
          <ZScroll contentContainerStyle={z.screenPad}>
            <Card testID="tu-load-error">
              <Text style={styles.errorText}>{loadError}</Text>
              <ZButton title={t('common.retry')} icon="sync" onPress={load} style={{ marginTop: 12 }} testID="tu-load-retry" />
            </Card>
          </ZScroll>
        ) : null}
      </Page>
    );
  }

  const finalSubmit = async (details: CertificationDetails): Promise<void> => {
    // 2026-12-04 (audit H5): one final submission at a time.
    if (submitting.current) return;
    submitting.current = true;
    try {
      if (await app.store.meeting(app.userId, true)) {
        ui.alert(t('tu.pendingMeeting.title'), t('tu.pendingMeeting.text'), [{ text: t('common.ok'), onPress: () => nav.push('SubmitParameters') }], false);
        return;
      }
      ui.showLoading();
      let r;
      try {
        r = await finalSubmitTechnologyUpgradation(app, details);
      } catch (e) {
        ui.hideLoading();
        // 2026-12-04 (audit M6): the reason, with Retry.
        showFailureWithRetry(ui, t, failureMessage(e, t) === t('flow.noNetwork') ? t('flow.noNetwork') : shownError(e, t), () => finalSubmit(details));
        return;
      }
      ui.hideLoading();
      if (isSuccess(r)) {
        await technologyUpgradationSubmitted(app);
        ui.alert(t('tu.submitted.title'), t('tu.submitted.text'), [{ text: t('common.ok'), onPress: () => nav.replace('Attendance') }], false);
      } else {
        // 2026-12-04 (audit M6): a refusal said nothing before; now its message (or the Admin text), with Retry.
        showFailureWithRetry(ui, t, refusalMessage(r, t('messages.failedToSubmit')), () => finalSubmit(details));
      }
    } finally {
      submitting.current = false;
    }
  };

  const onFinalSubmission = () => {
    const details = tu.certificationDetails(data, cert);
    if (!details) return;
    ui.custom(
      close => (
        <RejectCommentDialog
          t={t}
          existing={[isAccepted(details), details.Comments ?? null]}
          onClose={close}
          onSubmit={(accepted, comment) => {
            close();
            details.Comments = comment;
            details.IsApproved = accepted ? 1 : 2;
            finalSubmit(details);
          }}
        />
      ),
      () => undefined,
    );
  };

  return (
    <Page testID="technology-upgradation">
      {header}
      {selected ? (
        <TechnologyDetailsView app={app} data={data} cert={cert} technology={selected} onDone={() => (setSelected(null), refresh())} onValidated={refresh} />
      ) : (
        <TechnologiesList app={app} data={data} cert={cert} onSelect={setSelected} onFinalSubmission={onFinalSubmission} onValidated={refresh} />
      )}
    </Page>
  );
}

/** TechnologiesListFragment */
function TechnologiesList({
  app,
  data,
  cert,
  onSelect,
  onFinalSubmission,
  onValidated,
}: {
  app: SaApp;
  data: FinancialAssistanceDetailsResponse;
  cert: string;
  onSelect: (t: TechnologyDetails) => void;
  onFinalSubmission: () => void;
  onValidated: () => void;
}) {
  const t = useT();
  const bottomInset = useBottomInset();
  const items = tu.technologies(data, cert) ?? [];
  const certificate = tu.copyOfCertificate(data, cert);
  const cheque = tu.copyOfCancelledCheque(data, cert);
  const anyIncomplete = items.some(x => !x.isCompleted);
  const enabled = !anyIncomplete && (certificate == null || !!certificate.isValidateClicked) && (cheque == null || !!cheque.isValidateClicked);
  const done = items.filter(x => x.isCompleted).length;
  // 2026-12-04: the last button scrolls clear of the phone's navigation bar.
  return (
    <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]}>
      <SectionLabel label={t('tu.list.technologies')} right={<Text style={z.muted}>{t('tu.list.completedCount', { Done: done, Total: items.length })}</Text>} />
      {items.map((x, i) => (
        <Card key={`${x.Id}-${i}`} onPress={() => onSelect(x)} style={styles.techRow} testID={`tu-tech-${i}`}>
          <View style={[styles.well, !x.isCompleted && { backgroundColor: C.muted }]}>
            <ZIcon name="settings" size={20} color={x.isCompleted ? C.primary : C.tMuted} />
          </View>
          <View style={styles.flex}>
            <Text style={styles.techName}>{x.TechnologyName ?? ''}</Text>
            <View style={styles.techMeta}>
              <Badge label={x.isCompleted ? t('tu.list.completed') : t('tu.list.notCompleted')} tone={x.isCompleted ? 'success' : 'neutral'} small testID={`tu-tech-${i}-status`} />
            </View>
          </View>
          <ZIcon name="chevron-right" size={18} color={C.tMuted} />
        </Card>
      ))}
      {certificate ? (
        <>
          <SectionLabel label={t('tu.list.certificate')} style={styles.section} />
          <DocumentRow app={app} document={certificate} technologyCode="" onValidated={onValidated} testID="tu-certificate" />
        </>
      ) : null}
      <SectionLabel label={t('tu.list.financialDetails')} style={styles.section} />
      {cheque ? <DocumentRow app={app} document={cheque} technologyCode="" onValidated={onValidated} testID="tu-cheque" /> : null}
      <Summary data={data} cert={cert} items={items} />
      <ZButton title={t('tu.list.finalSubmission')} disabled={!enabled} onPress={onFinalSubmission} style={styles.bigButton} testID="tu-final-submission" />
      {!enabled ? <Text style={styles.hint}>{t('tu.list.finalSubmissionHint')}</Text> : null}
    </ZScroll>
  );
}

/** TechnologiesListFragment.showSummary: the technologies whose documents were accepted, the total and the eligible amount. */
function Summary({ data, cert, items }: { data: FinancialAssistanceDetailsResponse; cert: string; items: TechnologyDetails[] }) {
  const t = useT();
  const details = tu.certificationDetails(data, cert);
  const percentage = details?.EligibleSubsidyPer;
  const maxSubsidy = details?.MaxEligibleSubsidy;
  if (percentage == null || maxSubsidy == null) return null;
  const accepted = items.filter(x => x.TechnologyCode != null && !tu.isAnyDocumentRejected(data, cert, x.TechnologyCode));
  if (accepted.length === 0) return null;
  let total = 0;
  for (const x of accepted) {
    const amount = Number(x.AmountPaid);
    if (x.AmountPaid != null && Number.isFinite(amount)) total += amount;
  }
  const eligible = (total * percentage) / 100;
  return (
    <View>
      <SectionLabel label={t('tu.summary.heading')} style={styles.section} />
      <Card style={styles.summary} testID="tu-summary">
        <SummaryRow label={t('tu.summary.technologyHead')} value={t('tu.summary.amountHead')} head />
        {accepted.map((x, i) => (
          <SummaryRow key={`${x.Id}-${i}`} label={x.TechnologyName ?? ''} value={twoDecimals(x.AmountPaid) ?? ''} />
        ))}
        <SummaryRow label={t('tu.summary.total')} value={twoDecimals(total) ?? ''} bold />
        {/* The legacy showed a fixed 300000.00 above the maximum, whatever the maximum was. */}
        <SummaryRow label={t('tu.summary.eligible')} value={eligible <= maxSubsidy ? (twoDecimals(eligible) ?? '') : '300000.00'} bold accent />
      </Card>
    </View>
  );
}

function SummaryRow({ label, value, bold, head, accent }: { label: string; value: string; bold?: boolean; head?: boolean; accent?: boolean }) {
  return (
    <View style={[styles.summaryRow, (bold || head) && styles.summaryRule]}>
      <Text style={[styles.summaryLabel, head && styles.summaryHead, bold && styles.summaryBold]}>{label}</Text>
      <Text style={[styles.summaryValue, head && styles.summaryHead, bold && styles.summaryBold, accent && { color: C.primaryDark }]}>{value}</Text>
    </View>
  );
}

/** showDetails / showCertificationDetails: the technology's details and documents, PROCEED. */
function TechnologyDetailsView({
  app,
  data,
  cert,
  technology: tech,
  onDone,
  onValidated,
}: {
  app: SaApp;
  data: FinancialAssistanceDetailsResponse;
  cert: string;
  technology: TechnologyDetails;
  onDone: () => void;
  onValidated: () => void;
}) {
  const ui = useUi();
  const t = useT();
  const bottomInset = useBottomInset();
  const code = tech.TechnologyCode ?? '';
  const [amount, setAmount] = useState(tech.AmountPaid ?? '');
  const purchased = tu.purchasedTechnology(data, cert, code);
  const invoice = tu.copyOfInvoice(data, cert, code);
  const validated = !!invoice?.isValidateClicked && !!purchased?.isValidateClicked;

  const editAmount = () =>
    ui.custom(
      close => (
        <AmountDialog
          t={t}
          initial={amount}
          onDone={v => {
            close();
            if (v != null) setAmount(v);
          }}
        />
      ),
      () => undefined,
    );

  const proceed = async () => {
    if ((tech.AmountPaid ?? '') !== amount) {
      if (!tech.Id || amount === '') return;
      ui.showLoading();
      try {
        const r = await app.api.updateTechnology(app.zedId, tech.Id, amount);
        ui.hideLoading();
        if (!isSuccess(r)) return r?.errorMessage ? ui.showAlert(r.errorMessage) : undefined;
        tech.AmountPaid = amount;
      } catch (e) {
        ui.hideLoading();
        return ui.showAlert(failureMessage(e, t));
      }
    }
    if (!invoice?.isValidateClicked || !purchased?.isValidateClicked) return ui.snackbar(t('tu.details.documentsNotValidated'));
    tech.isCompleted = true;
    onDone();
  };

  const rows: Array<{ label: string; value: string; onEdit?: () => void; testID?: string }> = technologyRows(tech, t).map(([label, value]) => ({ label, value }));
  if (tech.AmountPaid != null) rows.push({ label: t('tu.details.amountPaid'), value: amount, onEdit: editAmount, testID: 'tu-amount' });
  if (tech.ModeOfPayment != null) rows.push({ label: t('tu.details.paymentMode'), value: tech.ModeOfPayment });

  // 2026-12-04: the last button scrolls clear of the phone's navigation bar.
  return (
    <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]}>
      <Card>
        <Text style={styles.cardLabel}>{t('tu.details.cardLabel')}</Text>
        <Text style={styles.techTitle} testID="tu-tech-title">
          {tech.TechnologyName ?? ''}
        </Text>
      </Card>
      {rows.length > 0 ? (
        <Card style={styles.details}>
          {rows.map((row, i) => (
            <ReadOnlyField key={row.label} label={row.label} value={row.value} onEdit={row.onEdit} last={i === rows.length - 1} testID={row.testID} />
          ))}
        </Card>
      ) : null}
      {purchased || invoice ? <SectionLabel label={t('tu.details.documents')} style={styles.section} /> : null}
      {purchased ? <DocumentRow app={app} document={purchased} technologyCode={code} onValidated={onValidated} testID="tu-purchased" /> : null}
      {invoice ? <DocumentRow app={app} document={invoice} technologyCode={code} onValidated={onValidated} testID="tu-invoice" /> : null}
      <ZButton title={t('tu.details.proceed')} disabled={!validated} onPress={proceed} style={styles.bigButton} testID="tu-proceed" />
      {!validated ? <Text style={styles.hint}>{t('tu.details.proceedHint')}</Text> : null}
    </ZScroll>
  );
}

/** A dialog in the redesign's look: white card, bold title and the close icon (`t` of the page: the dialogs are drawn outside it). */
function ZDialog({ t, title, onClose, children, testID }: { t: T; title?: string | null; onClose?: () => void; children: React.ReactNode; testID?: string }) {
  return (
    <View style={styles.dialog} testID={testID}>
      <View style={styles.dialogHead}>
        <Text style={styles.dialogTitle}>{title ?? ''}</Text>
        {onClose ? (
          <Pressable onPress={onClose} hitSlop={10} testID="dialog-close" accessibilityLabel={t('common.close')}>
            <ZIcon name="close" size={20} color={C.tSecondary} />
          </Pressable>
        ) : null}
      </View>
      <ZScroll keyboardShouldPersistTaps="handled">{children}</ZScroll>
    </View>
  );
}

/** TextInputHelper.showInputAlert: "Enter Value" (numeric), OK / Cancel. */
function AmountDialog({ t, initial, onDone }: { t: T; initial: string; onDone: (v: string | null) => void }) {
  const [value, setValue] = useState(initial);
  return (
    <ZDialog t={t} title={t('tu.amount.title')} testID="amount-dialog">
      <Field value={value} onChangeText={v => setValue(numericFilter(v))} keyboardType="number-pad" maxLength={NUMERIC_MAX_LENGTH} testID="amount-input" />
      <View style={styles.dialogButtons}>
        <ZButton title={t('common.cancel')} variant="ghost" small onPress={() => onDone(null)} style={styles.flex} testID="amount-cancel" />
        <ZButton title={t('common.ok')} small onPress={() => onDone(value)} style={styles.flex} testID="amount-ok" />
      </View>
    </ZDialog>
  );
}

/** layout_review_item for a document: its image (or the PDF icon), name and date, VIEW, VALIDATE / EDIT. */
function DocumentRow({ app, document, technologyCode, onValidated, testID }: { app: SaApp; document: FinancialAssistanceDocument; technologyCode: string; onValidated: () => void; testID: string }) {
  const ui = useUi();
  const t = useT();
  // The Verify Evidence dialog draws in UiHost, outside SaAppProvider: it gets the app and the capturer from here.
  const capturer = useSaPhotoCapture();
  const [viewed, setViewed] = useState(false);
  const photoId = document.PhotoId ?? '';
  const isPdf = photoId.toLowerCase().endsWith('.pdf');
  const url = photoId ? app.api.technologyUpgradationPhotoUrl(app.zedId, photoId) : null;
  const hasData = hasVerificationData(document);

  const view = async () => {
    if (!url) return;
    ui.showLoading();
    try {
      const path = await zedDevice().downloadFile(url, photoId, app.session.appToken);
      setViewed(true);
      if (isPdf) zedDevice().openPdf(path, photoId);
      else zedDevice().openImage(path);
    } catch (e) {
      ui.showAlert(failureMessage(e, t));
    } finally {
      ui.hideLoading();
    }
  };

  const validate = () =>
    ui.custom(
      close => (
        <VerifyEvidenceDialog
          t={t}
          app={app}
          capturer={capturer}
          document={document}
          technologyCode={technologyCode}
          onClose={close}
          onSubmit={async () => {
            close();
            ui.showLoading();
            try {
              const r = await app.api.validateEvidence({
                id: document.Id ?? 0,
                zedId: app.zedId,
                certificationType: document.CertificationType ?? '',
                isVerified: document.IsVerified ?? '',
                remarks: document.AssessorRemarks,
                sourceOfValidation: document.SourceOfValidation,
                attachments: document.uploadedAttachments ?? [],
              });
              ui.hideLoading();
              if (isSuccess(r)) {
                document.isValidateClicked = true;
                onValidated();
              } else {
                ui.showAlert(refusalMessage(r, t('messages.unknownError')));
              }
            } catch (e) {
              ui.hideLoading();
              ui.showAlert(failureMessage(e, t));
            }
          }}
        />
      ),
      () => undefined,
    );

  const validateTitle = hasData || document.isValidateClicked ? t('tu.document.edit') : t('tu.document.validate');
  const validateEnabled = hasData || viewed || !!document.isValidateClicked;
  return (
    <Card style={styles.doc} testID={testID}>
      <View style={styles.docThumb}>
        {isPdf ? (
          <ZIcon name="document" size={26} color={C.danger} />
        ) : url ? (
          <Image source={{ uri: url }} style={StyleSheet.absoluteFill} resizeMode="cover" />
        ) : (
          <ZIcon name="image" size={24} color={C.primary} />
        )}
      </View>
      <View style={styles.flex}>
        <Text style={styles.docName}>
          {document.Name ?? ''}
        </Text>
        <Text style={styles.docDate}>{t('tu.document.capturedAt', { Date: document.CreatedDate ?? '' })}</Text>
        {document.isValidateClicked ? (
          <View style={styles.docBadge}>
            <Badge label={t('tu.document.validated')} tone="success" small />
          </View>
        ) : null}
      </View>
      <View style={styles.docButtons}>
        <ZButton title={t('tu.document.view')} small variant="outline" onPress={view} style={styles.docButton} testID={`${testID}-view`} />
        <ZButton title={validateTitle} small onPress={validate} disabled={!validateEnabled} style={styles.docButton} testID={`${testID}-validate`} />
      </View>
    </Card>
  );
}

/** Two radio cards (the legacy YesNo): the first green, the second red when chosen; testIDs `${prefix}-${option}`; `labels` shown for the options. */
function TwoChoice({ label, options, labels, value, onChange, testID }: { label: string; options: [string, string]; labels: [string, string]; value: string | null; onChange: (v: string) => void; testID: string }) {
  return (
    <View style={styles.choiceBox} testID={testID}>
      <Text style={styles.choiceLabel}>{label}</Text>
      <View style={styles.choices}>
        {options.map((o, i) => {
          const on = value === o;
          const tone = i === 0 ? { fg: C.success, bg: C.successBg } : { fg: C.danger, bg: C.dangerBg };
          return (
            <Pressable
              key={o}
              style={[styles.choice, on && { borderColor: tone.fg, backgroundColor: tone.bg }, on && styles.choiceOn]}
              onPress={() => onChange(o)}
              accessibilityRole="radio"
              accessibilityState={{ selected: on }}
              testID={`${testID}-${o}`}>
              <View style={[styles.radio, { borderColor: on ? tone.fg : C.border }]}>{on ? <View style={[styles.radioDot, { backgroundColor: tone.fg }]} /> : null}</View>
              <Text style={[styles.choiceText, on && { color: tone.fg }, on && styles.choiceTextOn]}>{labels[i]}</Text>
            </Pressable>
          );
        })}
      </View>
    </View>
  );
}

/** A tick box with its label (the legacy CheckBox). */
function TickBox({ label, checked, onChange, testID }: { label: string; checked: boolean; onChange: (c: boolean) => void; testID?: string }) {
  return (
    <Pressable style={styles.tickRow} onPress={() => onChange(!checked)} accessibilityRole="checkbox" accessibilityState={{ checked }} testID={testID}>
      <View style={[styles.tick, checked && styles.tickOn]}>{checked ? <ZIcon name="check" size={14} color={C.tInverse} strokeWidth={2.6} /> : null}</View>
      <Text style={styles.tickLabel}>{label}</Text>
    </Pressable>
  );
}

/** TechUpgradationCertificateValidationFragment: "Verify Evidence". */
function VerifyEvidenceDialog({
  t,
  app,
  capturer,
  document,
  technologyCode,
  onClose,
  onSubmit,
}: {
  t: T;
  /** Passed in: the dialog renders in UiHost, outside SaAppProvider, so useSa() would throw here. */
  app: SaApp;
  capturer: Capturer;
  document: FinancialAssistanceDocument;
  technologyCode: string;
  onClose: () => void;
  onSubmit: () => void;
}) {
  const ui = useUi();
  const [verified, setVerified] = useState<string | null>(document.IsVerified ?? null);
  const [remarks, setRemarks] = useState(document.AssessorRemarks ?? '');
  const [attachments, setAttachments] = useState<PhotoData[]>(document.uploadedAttachments ?? []);
  const askAttachments = shouldAskForAttachments(document, technologyCode);
  return (
    <ZDialog t={t} title={t('tu.verify.title')} onClose={onClose}>
      <View testID="verify-dialog">
        <TwoChoice label={t('tu.verify.verified')} options={[YES, NO]} labels={[t('common.yes'), t('common.no')]} value={verified} onChange={setVerified} testID="verify-verified" />
        {askAttachments && verified === YES ? (
          <PhotosField label={t('tu.verify.captureEvidences')} photos={attachments} onChange={setAttachments} capturer={capturer} store={app.photos} maxPhotos={5} testID="verify-attachments" />
        ) : null}
        <Field label={t('tu.verify.remarks')} value={remarks} onChangeText={setRemarks} multiline maxLength={500} testID="verify-remarks" />
        <ZButton
          title={t('common.submit')}
          onPress={() => {
            document.IsVerified = verified;
            document.AssessorRemarks = remarks.trim() === '' ? null : remarks;
            document.uploadedAttachments = attachments as ConsultantPhoto[];
            if (!validateVerificationData(document, technologyCode)) return ui.snackbar(t('tu.verify.enterDetails'));
            onSubmit();
          }}
          testID="verify-submit"
        />
      </View>
    </ZDialog>
  );
}

/** RejectCommentFragment: "Confirm Final Submit". */
function RejectCommentDialog({ t, existing, onClose, onSubmit }: { t: T; existing: [boolean | null, string | null]; onClose: () => void; onSubmit: (accepted: boolean, comment: string) => void }) {
  const ui = useUi();
  const [response, setResponse] = useState<string | null>(existing[0] == null ? null : existing[0] ? YES : NO);
  const [comment, setComment] = useState(existing[1] ?? '');
  const [commentError, setCommentError] = useState<string | null>(null);
  const [confirmed, setConfirmed] = useState(false);
  return (
    <ZDialog t={t} title={t('tu.finalSubmit.title')} onClose={onClose}>
      <View testID="final-submit-dialog">
        <TwoChoice
          label={t('tu.finalSubmit.select')}
          options={['Accept', 'Reject']}
          labels={[t('tu.finalSubmit.accept'), t('tu.finalSubmit.reject')]}
          value={response === YES ? 'Accept' : response === NO ? 'Reject' : null}
          onChange={v => setResponse(v === 'Accept' ? YES : NO)}
          testID="tu-decision"
        />
        <Field label={t('tu.finalSubmit.comments')} value={comment} onChangeText={v => (setComment(v), setCommentError(null))} error={commentError} multiline maxLength={500} testID="tu-comments" />
        <TickBox label={t('tu.dataCorrect.checkbox')} checked={confirmed} onChange={setConfirmed} testID="tu-confirm" />
        <ZButton
          title={t('common.submit')}
          onPress={() => {
            if (response == null) return;
            if (comment.trim() === '') return setCommentError(t('tu.finalSubmit.required'));
            if (!confirmed) return ui.snackbar(t('tu.finalSubmit.pleaseConfirm'));
            onSubmit(response === YES, comment);
          }}
          style={styles.dialogSubmit}
          testID="tu-submit"
        />
      </View>
    </ZDialog>
  );
}

const styles = StyleSheet.create({
  errorText: { fontSize: 14, color: C.tPrimary, lineHeight: 20 },
  flex: { flex: 1 },
  section: { marginTop: 12 },
  techRow: { flexDirection: 'row', alignItems: 'center', borderWidth: 1, borderColor: C.border },
  well: { width: 44, height: 44, borderRadius: 10, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', marginRight: 12 },
  techName: { fontSize: 15, fontWeight: '700', color: C.tPrimary },
  techMeta: { flexDirection: 'row', marginTop: 6 },
  bigButton: { minHeight: 52, borderRadius: 12, marginTop: 12 },
  hint: { fontSize: 11, color: C.tMuted, textAlign: 'center', marginTop: 8 },
  summary: { paddingVertical: 6 },
  summaryRow: { flexDirection: 'row', alignItems: 'center', paddingVertical: 8 },
  summaryRule: { borderTopColor: C.divider, borderTopWidth: 1 },
  summaryLabel: { flex: 1, fontSize: 14, color: C.tPrimary, marginRight: 8 },
  summaryValue: { fontSize: 14, color: C.tPrimary },
  summaryHead: { fontSize: 11, fontWeight: '600', color: C.tSecondary, letterSpacing: 0.4 },
  summaryBold: { fontWeight: '700' },
  cardLabel: { fontSize: 12, fontWeight: '700', color: C.primaryDark },
  techTitle: { fontSize: 18, fontWeight: '700', color: C.tPrimary, marginTop: 4 },
  details: { paddingVertical: 4 },
  detail: { flexDirection: 'row', alignItems: 'center', paddingVertical: 10 },
  detailDivider: { borderBottomColor: C.divider, borderBottomWidth: 1 },
  detailLabel: { fontSize: 11, fontWeight: '600', color: C.tSecondary, letterSpacing: 0.3 },
  detailValue: { fontSize: 15, color: C.tPrimary, marginTop: 2 },
  editIcon: { padding: 6 },
  doc: { flexDirection: 'row', alignItems: 'center', borderWidth: 1, borderColor: C.border },
  docThumb: { width: 56, height: 56, borderRadius: 10, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', overflow: 'hidden', marginRight: 12 },
  docName: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  docDate: { fontSize: 11, color: C.tSecondary, marginTop: 2 },
  docBadge: { flexDirection: 'row', marginTop: 4 },
  docButtons: { gap: 6, marginLeft: 8 },
  docButton: { minWidth: 88 },
  dialog: { backgroundColor: C.surface, borderRadius: 16, padding: 18, margin: 20, maxHeight: '90%' },
  dialogHead: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginBottom: 12 },
  dialogTitle: { fontSize: 17, fontWeight: '700', color: C.tPrimary },
  dialogButtons: { flexDirection: 'row', gap: 10 },
  dialogSubmit: { marginTop: 8 },
  choiceBox: { marginBottom: 14 },
  choiceLabel: { fontSize: 12, fontWeight: '600', color: C.tSecondary, marginBottom: 6 },
  choices: { flexDirection: 'row', gap: 10 },
  choice: { flex: 1, minHeight: 48, borderRadius: 10, borderWidth: 1, borderColor: C.border, backgroundColor: C.surface, flexDirection: 'row', alignItems: 'center', paddingHorizontal: 12 },
  radio: { width: 18, height: 18, borderRadius: 9, borderWidth: 2, alignItems: 'center', justifyContent: 'center', marginRight: 10 },
  radioDot: { width: 9, height: 9, borderRadius: 5 },
  choiceText: { fontSize: 15, color: C.tPrimary },
  choiceOn: { borderWidth: 2 },
  choiceTextOn: { fontWeight: '700' },
  tickRow: { flexDirection: 'row', alignItems: 'flex-start', paddingVertical: 8 },
  tick: { width: 22, height: 22, borderRadius: 6, borderWidth: 2, borderColor: C.border, alignItems: 'center', justifyContent: 'center' },
  tickOn: { backgroundColor: C.primary, borderColor: C.primary },
  tickLabel: { flex: 1, fontSize: 13, color: C.tPrimary, marginLeft: 10, lineHeight: 18 },
});
