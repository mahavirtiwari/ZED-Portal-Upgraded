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
  type PhotoData,
} from '@zed/shared';
import { icons } from '../assets/icons';
import { useMsme } from '../app/context';
import { useScreenCapture } from '../components/capture';
import { MSME_BASIC_INFO } from '../forms';
import { RequirementVideoButton } from '../components/RequirementVideoButton';
import { helpOf, useNcHelpActions, useNcHelpAll, usePlain } from '../components/NcHelp';
import { NcCameraPhotos } from '../components/NcCameraPhotos';
import { dueOf, ncNodes, nodePhotoCount, nodeRemark, nodeReplied, nodeSaved, type NcNode } from '../components/NcReplies';
import type { NcHelpRequirement } from '../api';
import {
  elementNo,
  normalizeNcDetails,
  setNcDetails,
  Status,
  updateMsmeSurveillanceStatus,
  type CertificationDetails,
  type CertificationType,
  type NcDetails,
  type NcFormField,
  type ProductDetailsNc,
  ncFieldValue,
  ncFieldMaxPhotos,
  isNcPhotoField,
  certificationLabel,
} from '../models';
import { queueNcCheckpoint, queueNcProduct, queueNcRequirement, queueNcSitePhotos } from '../sync/queue';
import { certification, submitNcCheckpoint, submitNcProduct, submitNcRequirement, submitNcSitePhotos } from '../sync/submissions';
import { clearSubmitted, markNcAnswered } from '../sync/submitted';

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
          await clearSubmitted(app);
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

/** The round now open (1-5), or null. */
function openRound(details: CertificationDetails | null | undefined): number | null {
  if (!details) return null;
  const statuses = [details.nc1Status, details.nc2Status, details.nc3Status, details.nc4Status, details.nc5Status];
  const i = statuses.findIndex(s => s === 1);
  return i >= 0 ? i + 1 : null;
}

/**
 * 2026-12-21 (approved design msme-app-nc-reply-design.html, screen 1): "Close your non-conformances". A summary (replied of all,
 * the round and its last day), then per parameter each requirement with an NC as a card, its number and name large, and under it,
 * as tree branches, only the checkpoints the round raised: "Checkpoint N", Reply needed / Replied, the checkpoint (smaller), its
 * conformance, and Reply / View / edit. Site Exterior, Basic Information and Products NCs keep their screens. Close works only
 * once every NC has a reply.
 */
export function NcDetailsScreen() {
  const { app, type, surveillance, details } = useNcContext();
  const nav = useNavigation();
  const ui = useUi();
  const nc = details?.activeNcDetails ?? null;
  // The NC help only where the NC details on the phone do not say which checkpoints were raised (kept from before 2026-12-20).
  const unmarked = (nc?.parameters ?? []).some(e => (e.requirements ?? []).some(r => !(r.options ?? []).some(o => o.ncRaised === true)));
  const help = useNcHelpAll(app, type, surveillance, unmarked);
  const nodes = ncNodes(nc, help);

  let total = nodes.length;
  let done = nodes.filter(nodeReplied).length;
  if (nc?.siteExteriorPhotoData != null) {
    total++;
    if (nc.sitePhotosSubmitted) done++;
  }
  for (const f of nc?.formFields ?? []) {
    total++;
    if (f.answered) done++;
  }
  for (const p of nc?.products ?? []) {
    total++;
    if (p.status === Status.SUBMITTED) done++;
  }
  const left = total - done;
  const all = left === 0;
  const round = openRound(details);
  const due = dueOf(nc?.ncDueDate);

  const heading = usePlain('app.msme.nc.list.heading');
  const lead = usePlain(all ? 'app.msme.nc.list.leadDone' : 'app.msme.nc.list.lead');
  const progress = usePlain(all ? 'app.msme.nc.list.allReplied' : 'app.msme.nc.list.progress', { Done: done, Total: total });
  const leftText = usePlain(all ? 'app.msme.nc.list.ready' : left === 1 ? 'app.msme.nc.list.leftOne' : 'app.msme.nc.list.left', { Left: left });
  const dueText = usePlain(
    due == null ? 'app.msme.nc.list.due' : due.days > 0 ? 'app.msme.nc.list.due' : due.days === 0 ? 'app.msme.nc.list.dueToday' : 'app.msme.nc.list.duePassed',
    { Round: round ?? '', Date: due?.text ?? '', Days: due?.days ?? '' },
  );
  const closeTitle = usePlain('app.msme.nc.list.close');
  const closeWaiting = usePlain('app.msme.nc.list.closeWaiting', { Total: total, Left: left });
  const closeHint = usePlain('app.msme.nc.list.closeHint');
  const closed = usePlain('app.msme.nc.list.closed');
  const repliedChip = usePlain('app.msme.nc.node.replied');
  const neededChip = usePlain('app.msme.nc.node.replyNeeded');

  if (!nc) return <NcFrame title={certificationLabel(type)}>{null}</NcFrame>;

  const openReply = (n: NcNode) =>
    nav.push('NcRequirement', {
      certificationType: type,
      isSurveillance: surveillance,
      requirementId: n.requirement.id,
      optionCode: n.option?.code ?? null,
      elementName: n.element.label ?? '',
      elementCode: n.major,
      sectionCode: n.element.code,
    });

  const sections: React.ReactNode[] = [];
  if (nc.siteExteriorPhotoData != null) {
    sections.push(
      <NcRow key="site" title="Site Exterior Photos">
        <NcOption label="Site Exterior Photos" submitted={!!nc.sitePhotosSubmitted} onPress={() => nav.push('NcSitePhotos', { certificationType: type, isSurveillance: surveillance })} testID="nc-site" />
      </NcRow>,
    );
  }
  if (nc.formFields && nc.formFields.length > 0) {
    sections.push(
      <NcRow key="fields" title="Basic Information">
        {nc.formFields.map(f => (
          <NcOption
            key={`${f.form}/${f.key}`}
            label={f.label}
            submitted={f.answered}
            onPress={() => nav.push('NcFormField', { certificationType: type, isSurveillance: surveillance, form: f.form, fieldKey: f.key })}
            testID={`nc-field-${f.key}`}
            chip={
              // 2026-12-21: Replied once the new answer (or the new photos) reached the server.
              <Text style={[styles.chip, f.answered ? styles.chipDone : styles.chipOpen]} testID={f.answered ? `nc-field-${f.key}-replied` : `nc-field-${f.key}-needed`}>
                {f.answered ? repliedChip : neededChip}
              </Text>
            }
          />
        ))}
      </NcRow>,
    );
  }
  if (nc.products && nc.products.length > 0) {
    sections.push(
      <NcRow key="products" title="Products">
        {nc.products.map((p, i) => (
          <NcOption
            key={i}
            label={p.productName ?? ''}
            submitted={p.status === Status.SUBMITTED}
            onPress={() => nav.push('NcProduct', { certificationType: type, isSurveillance: surveillance, index: i })}
            testID={`nc-product-${i}`}
          />
        ))}
      </NcRow>,
    );
  }
  for (const element of nc.parameters ?? []) {
    const own = nodes.filter(n => n.element === element);
    if (own.length === 0) continue;
    const major = elementNo(element);
    sections.push(
      <View key={`e${element.id}`} style={styles.parameter} testID={`nc-parameter-${element.id}`}>
        <Text style={styles.parameterHead}>{`${major}. ${element.label ?? ''}`}</Text>
        {(element.requirements ?? []).map(r => {
          const branches = own.filter(n => n.requirement === r);
          if (branches.length === 0) return null;
          return (
            <View key={r.id} style={styles.reqCard} testID={`nc-card-${r.id}`}>
              <RequirementHead no={branches[0]!.requirementNo} name={r.label} videoUrl={r.videoUrl} code={r.code} />
              <View style={styles.tree}>
                <View style={styles.trunk} />
                {branches.map((n, i) => (
                  <NcBranch key={n.key} node={n} last={i === branches.length - 1} onOpen={() => openReply(n)} />
                ))}
              </View>
            </View>
          );
        })}
      </View>,
    );
  }

  const closeNc = async () => {
    if (!app.loginId || !all) return;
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
      if (details) markNcAnswered(details);
      await app.persist();
      await clearSubmitted(app);
      ui.toast(closed || 'Closed successfully', { long: true });
      nav.reset([{ name: 'Dashboard' }]);
    } else {
      ui.toast(r.errorMessage ?? UNKNOWN_ERROR, { long: true });
    }
  };

  return (
    <NcFrame title={certificationLabel(type)} testID="nc-details">
      <ScrollView>
        <View style={styles.page}>
          <Text style={styles.heading}>{heading}</Text>
          {lead ? <Text style={styles.lead}>{lead}</Text> : null}
          <View style={[styles.summary, all && styles.summaryDone]} testID="nc-summary">
            <View style={[styles.ring, all ? styles.ringDone : styles.ringOpen]}>
              <Text style={[styles.ringText, all ? styles.ringTextDone : styles.ringTextOpen]}>{`${done}/${total}`}</Text>
            </View>
            <View style={styles.summaryBody}>
              <Text style={styles.summaryTitle} testID="nc-progress">{progress}</Text>
              <Text style={styles.summaryLeft}>{leftText}</Text>
              {due && round ? (
                <Text style={[styles.due, due.days < 0 && styles.duePassed]} testID="nc-due">{`⏱ ${dueText}`}</Text>
              ) : null}
            </View>
          </View>
          {sections}
          <Pressable
            style={({ pressed }) => [styles.close, !all && styles.closeDisabled, pressed && all && styles.pressed]}
            onPress={closeNc}
            disabled={!all}
            accessibilityRole="button"
            accessibilityState={{ disabled: !all }}
            testID="nc-close">
            <Text style={[styles.closeText, !all && styles.closeTextDisabled]}>{closeTitle}</Text>
          </Pressable>
          <Text style={styles.closeHint} testID={all ? 'nc-close-hint' : 'nc-close-waiting'}>
            {all ? closeHint : closeWaiting}
          </Text>
        </View>
      </ScrollView>
    </NcFrame>
  );
}

/** The requirement as the card's heading: its number badge ("1.1") and its name, large; the requirement video button at the right. */
function RequirementHead({ no, name, videoUrl, code }: { no: string; name?: string | null; videoUrl?: string | null; code?: string | null }) {
  return (
    <View style={styles.reqHead}>
      <Text style={styles.reqNo}>{no}</Text>
      <Text style={styles.reqName}>{name?.trim() ?? ''}</Text>
      <RequirementVideoButton url={videoUrl} code={code ?? ''} />
    </View>
  );
}

/** "Conformance: Partial / No" just below the checkpoint. */
function ConformanceChip({ answer }: { answer: 'No' | 'Partial' | null }) {
  const label = usePlain('app.msme.nc.node.conformance');
  const no = usePlain('app.msme.nc.node.answerNo');
  const partial = usePlain('app.msme.nc.node.answerPartial');
  if (!answer) return null;
  return (
    <View style={styles.confRow} testID="nc-conformance">
      <Text style={styles.confLabel}>{label}</Text>
      <Text style={[styles.confChip, answer === 'No' ? styles.confNo : styles.confPartial]}>{answer === 'No' ? no : partial}</Text>
    </View>
  );
}

/** The checkpoint of a branch: "Checkpoint N" (or "Whole requirement"), a chip at the right, the checkpoint text and its conformance. */
function BranchHead({ node, chip }: { node: NcNode; chip?: React.ReactNode }) {
  const title = usePlain(node.no != null ? 'app.msme.nc.node.checkpoint' : 'app.msme.nc.node.whole', { No: node.no ?? '' });
  return (
    <>
      <View style={styles.branchTop}>
        <Text style={styles.branchTitle}>{title}</Text>
        {chip}
      </View>
      {node.option ? (
        <View testID={`checkpoint-${node.option.id}`}>
          <Text style={styles.cpText}>{node.option.label ?? ''}</Text>
          {(node.option.subOptions ?? []).map((s, j) => (
            <Text key={`${s.id}-${j}`} style={styles.cpSub}>{`•  ${s.label ?? ''}`}</Text>
          ))}
        </View>
      ) : null}
      <ConformanceChip answer={node.answer} />
    </>
  );
}

/** One NC as a branch of its requirement's tree. */
function NcBranch({ node, last, onOpen }: { node: NcNode; last: boolean; onOpen: () => void }) {
  const replied = nodeReplied(node);
  const saved = !replied && nodeSaved(node);
  const photos = nodePhotoCount(node);
  const chipText = usePlain(replied ? 'app.msme.nc.node.replied' : saved ? 'app.msme.nc.node.saved' : 'app.msme.nc.node.replyNeeded');
  const note = usePlain(
    saved ? 'app.msme.nc.node.summarySaved' : !replied ? 'app.msme.nc.node.noReply' : photos === 1 ? 'app.msme.nc.node.summaryOne' : 'app.msme.nc.node.summary',
    { Photos: photos },
  );
  const button = usePlain(replied || saved ? 'app.msme.nc.node.viewEdit' : 'app.msme.nc.node.reply');
  const id = node.option ? `${node.requirement.id}-${node.option.code}` : node.requirement.id;
  return (
    <View style={styles.branch} testID={`nc-node-${id}`}>
      {last ? <View style={styles.trunkCover} /> : null}
      <View style={styles.connector} />
      <View style={[styles.dot, replied ? styles.dotDone : styles.dotOpen]} />
      <View style={[styles.node, replied && styles.nodeDone]}>
        <BranchHead
          node={node}
          chip={
            <Text style={[styles.chip, replied ? styles.chipDone : saved ? styles.chipSaved : styles.chipOpen]} testID={replied ? 'nc-chip-replied' : 'nc-chip-needed'}>
              {chipText}
            </Text>
          }
        />
        <View style={styles.nodeFoot}>
          <Text style={styles.note}>{note}</Text>
          <Pressable
            style={({ pressed }) => [styles.nodeButton, replied || saved ? styles.viewButton : styles.replyButton, pressed && styles.pressed]}
            onPress={onOpen}
            accessibilityRole="button"
            testID={node.option ? `nc-reply-${id}` : `nc-requirement-${node.requirement.id}`}>
            <Text style={styles.nodeButtonText}>{button}</Text>
          </Pressable>
        </View>
      </View>
    </View>
  );
}

function NcRow({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <View style={styles.otherCard}>
      <Text style={styles.otherTitle}>{title}</Text>
      {children}
    </View>
  );
}

function NcOption({ label, submitted, onPress, testID, chip }: { label: string; submitted: boolean; onPress: () => void; testID?: string; chip?: React.ReactNode }) {
  return (
    <Pressable style={[styles.option, submitted && styles.optionDone]} onPress={onPress} testID={testID}>
      <Icon icon={submitted ? icons.nc_completed : icons.nc_to_start} />
      <Text style={styles.optionText}>{label}</Text>
      {chip}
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
  const { details } = useNcContext();
  const { form, fieldKey } = useRoute<{ form: string; fieldKey: string }>().params;
  const item: NcFormField | undefined = details?.activeNcDetails?.formFields?.find(f => f.form === form && f.key === fieldKey);
  if (!item) return null;
  // 2026-12-21: an Admin's own photo field is answered with new camera photos, never typed.
  return isNcPhotoField(item) ? <NcPhotoFieldForm item={item} /> : <NcTypedFieldForm item={item} />;
}

/** The field entered again (typed answers, as before 2026-12-21). */
function NcTypedFieldForm({ item }: { item: NcFormField }) {
  const { app, type } = useNcContext();
  const nav = useNavigation();
  const ui = useUi();
  const [value, setValue] = useState<unknown>(ncFieldValue(item));
  const [error, setError] = useState<string | undefined>();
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

/**
 * 2026-12-21 (the user: own photo fields can be "Validation required"): an NC on an Admin's own photo field. What the assessor
 * found (the field, the remark, the photos found not valid, the field's help), then new photos taken live with the camera only
 * (NcCameraPhotos: stamped thumbnails, removable before sending; at most the field's number), sent at once with
 * Msme/SubmitNcFormFieldPhotos (it needs the connection, as the typed answer); the server's refusal is shown as it says it.
 */
function NcPhotoFieldForm({ item }: { item: NcFormField }) {
  const { app, type } = useNcContext();
  const nav = useNavigation();
  const ui = useUi();
  const capturer = useScreenCapture('toast');
  const max = ncFieldMaxPhotos(item);
  const [photos, setPhotos] = useState<PhotoData[]>(item.photos ?? []);
  const [sending, setSending] = useState(false);
  const found = usePlain('app.msme.nc.reply.found');
  const remarkLabel = usePlain('app.msme.nc.reply.remark');
  const yours = usePlain('app.msme.nc.reply.yours');
  const back = usePlain('app.msme.nc.reply.back');
  const saveTitle = usePlain('app.msme.nc.reply.save');
  const previous = usePlain('app.msme.nc.field.previousPhotos', { Value: item.previousValue ?? '' });
  const sentCount = usePlain('app.msme.nc.field.sentPhotos', { Count: sentPhotoCount(item) });
  const needPhoto = usePlain('app.msme.nc.field.needPhoto');
  const tooMany = usePlain('app.msme.nc.field.tooMany', { Max: max });
  const offline = usePlain('app.msme.nc.field.offline');
  const sent = usePlain('app.msme.nc.field.sent');
  const hint = usePlain('app.msme.nc.field.hint');

  const changePhotos = (list: PhotoData[]) => {
    setPhotos(list);
    item.photos = list;
    app.persist();
  };

  const save = async () => {
    if (sending || !app.loginId) return;
    if (photos.length === 0) return ui.snackbar(needPhoto);
    if (photos.length > max) return ui.snackbar(tooMany);
    if (!(await isNetworkAvailable())) return ui.snackbar(offline);
    setSending(true);
    ui.showLoading();
    let r: BaseServiceResponse & { photoIds?: string[] | null };
    try {
      r = await app.api.submitNcFormFieldPhotos(app.loginId, type, item.form, item.key, photos);
    } catch (e) {
      r = { status: '0', errorMessage: e instanceof Error ? e.message : null };
    } finally {
      ui.hideLoading();
      setSending(false);
    }
    if (!isSuccess(r)) return ui.toast(r.errorMessage ?? UNKNOWN_ERROR, { long: true });
    item.answered = true;
    item.value = JSON.stringify(r.photoIds ?? []);
    item.photos = photos;
    await app.persist();
    if (sent) ui.toast(sent, { long: true });
    nav.pop();
  };

  return (
    <NcFrame title={certificationLabel(type)} testID="nc-field">
      <ScrollView keyboardShouldPersistTaps="handled">
        <View style={styles.page} testID="nc-photo-field">
          <Section no={1} title={found} testID="nc-found">
            <Text style={styles.fieldLabel} testID="nc-field-label">{item.label}</Text>
            {item.assessorRemarks ? (
              <View style={styles.remark} testID="nc-remark">
                <Text style={styles.remarkLabel}>{remarkLabel}</Text>
                <Text style={styles.remarkText}>{item.assessorRemarks}</Text>
              </View>
            ) : null}
            {item.previousValue && previous ? <Text style={styles.fieldNote} testID="nc-field-previous">{previous}</Text> : null}
            {item.help ? <FieldHelp text={item.help} /> : null}
          </Section>
          <Section no={2} title={yours} testID="nc-yours">
            <NcCameraPhotos photos={photos} onChange={changePhotos} capturer={capturer} store={app.photos} max={max} label={item.label} testID="nc-field-photos" />
            {item.answered && sentCount ? <Text style={styles.fieldNote} testID="nc-field-sent">{sentCount}</Text> : null}
          </Section>
          <View style={styles.footer}>
            <Pressable style={({ pressed }) => [styles.back, pressed && styles.pressed]} onPress={() => nav.pop()} accessibilityRole="button" testID="nc-back">
              <Text style={styles.backText}>{back}</Text>
            </Pressable>
            <Pressable
              style={({ pressed }) => [styles.save, pressed && styles.pressed, sending && styles.saveBusy]}
              onPress={save}
              disabled={sending}
              accessibilityRole="button"
              testID="nc-submit">
              <Text style={styles.saveText}>{saveTitle}</Text>
            </Pressable>
          </View>
          {hint ? <Text style={styles.footerHint}>{hint}</Text> : null}
        </View>
      </ScrollView>
    </NcFrame>
  );
}

/** How many photos the server took as a photo field's new answer (its stored JSON array of ids). */
function sentPhotoCount(f: NcFormField): number {
  if (!f.value) return 0;
  try {
    const list = JSON.parse(f.value);
    return Array.isArray(list) ? list.length : 0;
  } catch {
    return 0;
  }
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

/**
 * 2026-12-21 (approved design msme-app-nc-reply-design.html, screen 2): the reply to one NC, a raised checkpoint (or, when the
 * checkpoints are not known, the whole requirement), walking through the round's NCs with Previous / Next. 1 "What the assessor
 * found": the requirement, the checkpoint and its conformance, the assessor's remark once. 2 "How to close it": the Admin's NC help
 * (what to do, the template, the video), every level including Bronze. 3 "Your reply": live camera photos (no gallery, no file)
 * and a comment (500 characters, voice typing). Save sends it now, or keeps it on the phone and sends it when the connection returns.
 */
export function NcRequirementScreen() {
  const { app, type, surveillance, details } = useNcContext();
  const nav = useNavigation();
  const { requirementId, optionCode } = useRoute<{ requirementId: string; optionCode?: string | null }>().params;
  const nc = details?.activeNcDetails ?? null;
  const helpAll = useNcHelpAll(app, type, surveillance, !!nc);
  const nodes = ncNodes(nc, helpAll);
  const [current, setCurrent] = useState<string | null>(null);
  const start =
    nodes.find(n => n.requirement.id === requirementId && (optionCode == null || n.option?.code === optionCode)) ??
    nodes.find(n => n.requirement.id === requirementId) ??
    null;
  const chosen = current != null ? nodes.findIndex(n => n.key === current) : -1;
  const index = chosen >= 0 ? chosen : start ? nodes.indexOf(start) : 0;
  const node = nodes[index] ?? null;
  const previous = usePlain('app.msme.nc.reply.previous');
  const next = usePlain('app.msme.nc.reply.next');
  const position = usePlain('app.msme.nc.reply.position', { No: index + 1, Total: nodes.length });
  if (!node) return null;

  const go = (i: number) => {
    const n = nodes[i];
    if (n) setCurrent(n.key);
  };
  /** After a save: the next NC still without a reply, else back to the list. */
  const afterSave = () => {
    const after = [...nodes.slice(index + 1), ...nodes.slice(0, index)].find(n => !nodeReplied(n) && !nodeSaved(n));
    if (after) setCurrent(after.key);
    else nav.pop();
  };

  return (
    <NcFrame title={certificationLabel(type)} testID="nc-requirement">
      <ScrollView keyboardShouldPersistTaps="handled">
        <View style={styles.page}>
          <View style={styles.stepper} testID="nc-stepper">
            <Pressable onPress={() => go(index - 1)} disabled={index === 0} style={styles.stepButton} accessibilityRole="button" testID="nc-previous">
              <Text style={[styles.stepText, index === 0 && styles.stepTextOff]}>{previous}</Text>
            </Pressable>
            <View style={styles.stepMiddle}>
              <Text style={styles.stepPosition} testID="nc-position">{position}</Text>
              {nodes.length <= 12 ? (
                <View style={styles.dots}>
                  {nodes.map((n, i) => (
                    <View key={n.key} style={[styles.stepDot, nodeReplied(n) && styles.stepDotDone, i === index && styles.stepDotNow]} />
                  ))}
                </View>
              ) : null}
            </View>
            <Pressable onPress={() => go(index + 1)} disabled={index >= nodes.length - 1} style={styles.stepButton} accessibilityRole="button" testID="nc-next">
              <Text style={[styles.stepText, index >= nodes.length - 1 && styles.stepTextOff]}>{next}</Text>
            </Pressable>
          </View>
          <NcReplyForm key={node.key} node={node} helpAll={helpAll} onSaved={afterSave} />
        </View>
      </ScrollView>
    </NcFrame>
  );
}

/** A numbered section of the reply screen ("1 What the assessor found"). */
function Section({ no, title, children, testID }: { no: number; title: string; children: React.ReactNode; testID?: string }) {
  return (
    <View style={styles.section} testID={testID}>
      <View style={styles.sectionHead}>
        <Text style={styles.sectionNo}>{String(no)}</Text>
        <Text style={styles.sectionTitle}>{title}</Text>
      </View>
      {children}
    </View>
  );
}

function NcReplyForm({ node, helpAll, onSaved }: { node: NcNode; helpAll: NcHelpRequirement[] | null; onSaved: () => void }) {
  const { app, type, surveillance } = useNcContext();
  const nav = useNavigation();
  const ui = useUi();
  const capturer = useScreenCapture('toast');
  const { requirement, option } = node;
  const [comment, setComment] = useState((option ? option.ncComment : requirement.msmeRemarks) ?? '');
  const [photos, setPhotos] = useState<PhotoData[]>((option ? option.ncPhotos : requirement.photos) ?? []);
  const [error, setError] = useState<string | undefined>();
  const helpRequirement = helpOf(helpAll, node.element.code, requirement.code);
  // The video's title: the requirement ("1.1 Roles are defined"), else its parameter ("1. Leadership") as before.
  const title = requirement.label?.trim() ? `${node.requirementNo} ${requirement.label.trim()}` : `${node.major}. ${node.element.label ?? ''}`;
  const actions = useNcHelpActions(app, type, surveillance, title, helpRequirement, requirement.videoUrl);
  const found = usePlain('app.msme.nc.reply.found');
  const remarkLabel = usePlain('app.msme.nc.reply.remark');
  const howTo = usePlain('app.msme.nc.reply.howTo');
  const download = usePlain('app.msme.nc.reply.download');
  const watch = usePlain('app.msme.nc.reply.watch');
  const yours = usePlain('app.msme.nc.reply.yours');
  const commentLabel = usePlain('app.msme.nc.reply.comment');
  const back = usePlain('app.msme.nc.reply.back');
  const saveTitle = usePlain('app.msme.nc.reply.save');
  const hint = usePlain('app.msme.nc.reply.hint');
  const needPhoto = usePlain('app.msme.nc.reply.needPhoto');
  const needComment = usePlain('app.msme.nc.reply.needComment');
  const sent = usePlain('app.msme.nc.reply.sent');

  const remark = nodeRemark(node);
  const whatToDo = [...new Set(node.help.flatMap(h => h.whatToDo ?? []).map(a => a.trim()).filter(Boolean))];
  const templates = node.help.flatMap(h => h.templates ?? []).filter((t, i, list) => list.findIndex(x => x.id === t.id) === i);
  const showHelp = whatToDo.length > 0 || templates.length > 0 || actions.video != null;

  const changePhotos = (list: PhotoData[]) => {
    setPhotos(list);
    if (option) option.ncPhotos = list;
    else requirement.photos = list;
    app.persist();
  };

  const save = async () => {
    const value = valueOrNull(comment);
    if (photos.length === 0) return ui.snackbar(needPhoto);
    if (value == null) return setError(needComment || REQUIRED);
    const label = `${node.requirementNo}${node.no != null ? ` (${node.no})` : ''}`;
    let outcome: 'sent' | 'queued' | 'failed';
    if (option) {
      option.ncComment = value;
      option.ncPhotos = photos;
      option.ncStatus = Status.COMPLETED;
      await app.persist();
      outcome = await sendOrQueue(
        ui,
        () => submitNcCheckpoint(app, type, requirement, option, surveillance),
        () => queueNcCheckpoint(app, type, requirement.id, option.code, label, surveillance),
      );
    } else {
      requirement.msmeRemarks = value;
      requirement.photos = photos;
      requirement.status = Status.COMPLETED;
      await app.persist();
      outcome = await sendOrQueue(
        ui,
        () => submitNcRequirement(app, type, requirement, surveillance),
        () => queueNcRequirement(app, type, requirement.id, label, surveillance),
      );
    }
    if (outcome === 'sent' && sent) ui.toast(sent, { long: true });
    if (outcome !== 'failed') onSaved();
  };

  return (
    <View testID={option ? `nc-reply-form-${requirement.id}-${option.code}` : `nc-reply-form-${requirement.id}`}>
      <Section no={1} title={found} testID="nc-found">
        <View style={styles.reqCard}>
          <RequirementHead no={node.requirementNo} name={requirement.label} code={requirement.code} />
          <View style={styles.tree}>
            <View style={styles.trunk} />
            <View style={styles.branch}>
              <View style={styles.trunkCover} />
              <View style={styles.connector} />
              <View style={[styles.dot, styles.dotOpen]} />
              <View style={styles.node}>
                <BranchHead node={node} />
              </View>
            </View>
          </View>
        </View>
        {remark ? (
          <View style={styles.remark} testID="nc-remark">
            <Text style={styles.remarkLabel}>{remarkLabel}</Text>
            <Text style={styles.remarkText}>{remark}</Text>
          </View>
        ) : null}
      </Section>
      {showHelp ? (
        <Section no={2} title={howTo} testID="nc-how-to">
          {whatToDo.map((a, i) => (
            <Text key={i} style={styles.bullet}>{`•  ${a}`}</Text>
          ))}
          {templates.map(t => (
            <View key={t.id} style={styles.template} testID={`nc-template-${t.id}`}>
              <Text style={styles.templateTag}>{(t.fileType || 'file').toUpperCase()}</Text>
              <Text style={styles.templateName}>{t.name}</Text>
              <Pressable style={({ pressed }) => [styles.download, pressed && styles.pressed]} onPress={() => actions.download(t)} accessibilityRole="button" testID={`nc-help-template-${t.id}`}>
                <Text style={styles.smallButtonText}>{download}</Text>
              </Pressable>
            </View>
          ))}
          {actions.video ? (
            <Pressable style={({ pressed }) => [styles.watch, pressed && styles.pressed]} onPress={actions.play} accessibilityRole="button" testID="nc-help-video">
              <Text style={styles.watchText}>{`▶  ${watch}`}</Text>
            </Pressable>
          ) : null}
        </Section>
      ) : null}
      <Section no={showHelp ? 3 : 2} title={yours} testID="nc-yours">
        <NcCameraPhotos photos={photos} onChange={changePhotos} capturer={capturer} store={app.photos} max={5} />
        <Text style={styles.commentLabel}>
          {commentLabel}
          <Text style={styles.star}> *</Text>
        </Text>
        <TextField value={comment} onChange={v => (setComment(v), setError(undefined))} multiline maxLength={500} error={error} testID="nc-remarks" />
      </Section>
      <View style={styles.footer}>
        <Pressable style={({ pressed }) => [styles.back, pressed && styles.pressed]} onPress={() => nav.pop()} accessibilityRole="button" testID="nc-back">
          <Text style={styles.backText}>{back}</Text>
        </Pressable>
        <Pressable style={({ pressed }) => [styles.save, pressed && styles.pressed]} onPress={save} accessibilityRole="button" testID="nc-submit">
          <Text style={styles.saveText}>{saveTitle}</Text>
        </Pressable>
      </View>
      {hint ? <Text style={styles.footerHint}>{hint}</Text> : null}
    </View>
  );
}

export type { CertificationDetails };
export { errorOf };

const ORANGE = '#e67e22';
const TEAL = '#0f7c76';
const BLUE = '#2563a8';
const RED = '#c0392b';
const GREEN = '#1f7a45';

const styles = StyleSheet.create({
  ncRow: { flexDirection: 'row', alignItems: 'center', paddingRight: dimens.padding2 },
  ncCount: { padding: dimens.padding3, color: colors.ncRed, fontSize: dimens.textSize2, fontWeight: 'bold' },
  ncStatus: { paddingHorizontal: dimens.padding3, paddingBottom: dimens.padding3, fontSize: dimens.textSize, color: colors.black },
  divider: { height: 1, backgroundColor: colors.progressBarColor },
  whatIsNc: { textAlign: 'center', padding: dimens.padding2, fontSize: dimens.textSize, color: colors.black },
  legend: { flexDirection: 'row', alignItems: 'center', padding: dimens.padding3 },
  pressed: { opacity: 0.8 },
  // NC list (2026-12-21 design): no coloured side or top stripes; tints and thin full borders.
  page: { padding: 12 },
  heading: { fontSize: 20, fontWeight: 'bold', color: '#17363a' },
  lead: { fontSize: 14, lineHeight: 20, color: '#3c474e', marginTop: 4 },
  summary: { flexDirection: 'row', alignItems: 'center', borderWidth: 1, borderColor: '#f0d9a8', backgroundColor: '#fffaf0', borderRadius: 12, padding: 12, marginTop: 12 },
  summaryDone: { borderColor: '#bfe3cb', backgroundColor: '#f1faf4' },
  ring: { width: 58, height: 58, borderRadius: 29, borderWidth: 5, alignItems: 'center', justifyContent: 'center', marginRight: 12 },
  ringOpen: { borderColor: ORANGE },
  ringDone: { borderColor: GREEN },
  ringText: { fontSize: 15, fontWeight: 'bold' },
  ringTextOpen: { color: '#9a4f0c' },
  ringTextDone: { color: GREEN },
  summaryBody: { flex: 1 },
  summaryTitle: { fontSize: 16, fontWeight: 'bold', color: '#1d2327' },
  summaryLeft: { fontSize: 13, color: '#3c474e', marginTop: 2 },
  due: { fontSize: 13, fontWeight: 'bold', color: '#b35c00', marginTop: 6 },
  duePassed: { color: RED },
  parameter: { marginTop: 16 },
  parameterHead: { fontSize: 16, fontWeight: 'bold', color: '#17363a', marginBottom: 2 },
  reqCard: { borderWidth: 1, borderColor: '#d5dde0', borderRadius: 12, backgroundColor: '#ffffff', marginTop: 8, paddingBottom: 6 },
  reqHead: { flexDirection: 'row', alignItems: 'flex-start', padding: 12, paddingBottom: 6 },
  reqNo: { backgroundColor: '#17363a', color: '#ffffff', fontWeight: 'bold', fontSize: 14, borderRadius: 6, paddingHorizontal: 8, paddingVertical: 3, marginRight: 10, overflow: 'hidden' },
  reqName: { flex: 1, fontSize: 17, lineHeight: 23, fontWeight: 'bold', color: '#17363a' },
  tree: { paddingLeft: 26, paddingRight: 10 },
  trunk: { position: 'absolute', left: 18, top: 0, bottom: 14, width: 2, backgroundColor: TEAL },
  branch: { paddingTop: 8 },
  trunkCover: { position: 'absolute', left: -9, top: 30, bottom: -8, width: 4, backgroundColor: '#ffffff' },
  connector: { position: 'absolute', left: -8, top: 28, width: 12, height: 2, backgroundColor: TEAL },
  dot: { position: 'absolute', left: -12, top: 24, width: 10, height: 10, borderRadius: 5, borderWidth: 2, borderColor: '#ffffff' },
  dotOpen: { backgroundColor: ORANGE },
  dotDone: { backgroundColor: GREEN },
  node: { marginLeft: 6, borderWidth: 1, borderColor: '#e1e7ea', borderRadius: 10, padding: 10, backgroundColor: '#ffffff' },
  nodeDone: { backgroundColor: '#f1faf4', borderColor: '#bfe3cb' },
  branchTop: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' },
  branchTitle: { flex: 1, fontSize: 14, fontWeight: 'bold', color: TEAL },
  chip: { fontSize: 12, fontWeight: 'bold', borderRadius: 12, paddingHorizontal: 9, paddingVertical: 2, marginLeft: 8, overflow: 'hidden' },
  chipOpen: { backgroundColor: '#fdebd9', color: '#9a4f0c' },
  chipSaved: { backgroundColor: '#e6eef8', color: BLUE },
  chipDone: { backgroundColor: '#dff3e4', color: GREEN },
  cpText: { fontSize: 13, lineHeight: 18, color: '#3c474e', marginTop: 4 },
  cpSub: { fontSize: 12, lineHeight: 17, color: '#5b6b70', marginTop: 2, paddingLeft: 6 },
  confRow: { flexDirection: 'row', alignItems: 'center', marginTop: 6 },
  confLabel: { fontSize: 12, fontWeight: 'bold', color: '#5b6b70', marginRight: 6 },
  confChip: { fontSize: 12, fontWeight: 'bold', borderRadius: 10, paddingHorizontal: 8, paddingVertical: 1, overflow: 'hidden' },
  confNo: { backgroundColor: '#fdecea', color: '#a3261b' },
  confPartial: { backgroundColor: '#fff3dc', color: '#8a5200' },
  nodeFoot: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginTop: 8, flexWrap: 'wrap' },
  note: { flex: 1, minWidth: 120, fontSize: 12, color: '#5b6b70', marginRight: 8 },
  nodeButton: { borderRadius: 8, paddingHorizontal: 14, paddingVertical: 7 },
  replyButton: { backgroundColor: ORANGE },
  viewButton: { backgroundColor: TEAL },
  nodeButtonText: { color: '#ffffff', fontSize: 14, fontWeight: 'bold' },
  otherCard: { borderWidth: 1, borderColor: '#d5dde0', borderRadius: 12, backgroundColor: '#ffffff', padding: 10, marginTop: 12 },
  otherTitle: { fontSize: 16, fontWeight: 'bold', color: '#17363a' },
  option: { flexDirection: 'row', alignItems: 'center', marginTop: 8, backgroundColor: '#f6f8f9', borderRadius: 8, padding: 10 },
  optionDone: { backgroundColor: '#f1faf4' },
  optionText: { flex: 1, marginHorizontal: dimens.padding2, fontSize: 14, color: colors.black },
  close: { backgroundColor: GREEN, borderRadius: 10, paddingVertical: 14, alignItems: 'center', marginTop: 20 },
  closeDisabled: { backgroundColor: '#d3d8db' },
  closeText: { color: '#ffffff', fontSize: 16, fontWeight: 'bold' },
  closeTextDisabled: { color: '#6b767c' },
  closeHint: { fontSize: 12, color: '#5b6b70', textAlign: 'center', marginTop: 6, marginBottom: 16 },
  // NC reply
  stepper: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', borderWidth: 1, borderColor: '#d5dde0', borderRadius: 10, backgroundColor: '#ffffff', paddingVertical: 6 },
  stepButton: { paddingHorizontal: 12, paddingVertical: 6 },
  stepText: { fontSize: 14, fontWeight: 'bold', color: TEAL },
  stepTextOff: { color: '#b4bcc0' },
  stepMiddle: { alignItems: 'center', flex: 1 },
  stepPosition: { fontSize: 14, fontWeight: 'bold', color: '#1d2327' },
  dots: { flexDirection: 'row', marginTop: 4 },
  stepDot: { width: 8, height: 8, borderRadius: 4, backgroundColor: '#d3d8db', marginHorizontal: 2 },
  stepDotDone: { backgroundColor: GREEN },
  stepDotNow: { backgroundColor: ORANGE, width: 16 },
  section: { borderWidth: 1, borderColor: '#d5dde0', borderRadius: 12, backgroundColor: '#ffffff', padding: 12, marginTop: 12 },
  sectionHead: { flexDirection: 'row', alignItems: 'center', marginBottom: 6 },
  sectionNo: { width: 24, height: 24, borderRadius: 12, backgroundColor: '#17363a', color: '#ffffff', textAlign: 'center', lineHeight: 24, fontSize: 13, fontWeight: 'bold', marginRight: 8, overflow: 'hidden' },
  sectionTitle: { fontSize: 16, fontWeight: 'bold', color: '#17363a' },
  remark: { backgroundColor: '#fdf3e7', borderRadius: 8, padding: 10, marginTop: 10 },
  remarkLabel: { fontSize: 12, fontWeight: 'bold', color: '#9a4f0c', marginBottom: 2 },
  remarkText: { fontSize: 14, lineHeight: 20, color: '#1d2327' },
  bullet: { fontSize: 14, lineHeight: 20, color: '#1d2327', marginTop: 4 },
  template: { flexDirection: 'row', alignItems: 'center', flexWrap: 'wrap', borderWidth: 1, borderColor: '#dce6ee', borderRadius: 8, padding: 8, marginTop: 8, backgroundColor: '#f7fafd' },
  templateTag: { fontSize: 11, fontWeight: 'bold', color: BLUE, backgroundColor: '#e6eef8', borderRadius: 4, paddingHorizontal: 6, paddingVertical: 1, marginRight: 8, overflow: 'hidden' },
  templateName: { flex: 1, minWidth: 120, fontSize: 14, color: '#1d2327' },
  download: { backgroundColor: BLUE, borderRadius: 8, paddingHorizontal: 12, paddingVertical: 6, marginLeft: 8 },
  smallButtonText: { color: '#ffffff', fontSize: 13, fontWeight: 'bold' },
  watch: { backgroundColor: RED, borderRadius: 8, paddingVertical: 10, alignItems: 'center', marginTop: 10 },
  watchText: { color: '#ffffff', fontSize: 15, fontWeight: 'bold' },
  commentLabel: { fontSize: 14, fontWeight: 'bold', color: '#1d2327', marginTop: 14 },
  star: { color: RED },
  footer: { flexDirection: 'row', marginTop: 16 },
  back: { flex: 1, borderWidth: 2, borderColor: TEAL, borderRadius: 10, paddingVertical: 12, alignItems: 'center', marginRight: 8, backgroundColor: '#ffffff' },
  backText: { color: TEAL, fontSize: 15, fontWeight: 'bold' },
  save: { flex: 2, backgroundColor: GREEN, borderRadius: 10, paddingVertical: 12, alignItems: 'center' },
  saveText: { color: '#ffffff', fontSize: 15, fontWeight: 'bold' },
  footerHint: { fontSize: 12, color: '#5b6b70', textAlign: 'center', marginTop: 6, marginBottom: 16 },
  // NC on an Admin's photo field (2026-12-21)
  fieldLabel: { fontSize: 16, fontWeight: 'bold', color: '#17363a', marginTop: 2 },
  fieldNote: { fontSize: 13, color: '#3c474e', marginTop: 8 },
  saveBusy: { opacity: 0.6 },
});
