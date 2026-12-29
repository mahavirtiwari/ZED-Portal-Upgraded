import React from 'react';
import { Image, Pressable, StyleSheet, Text, View, type ImageSourcePropType } from 'react-native';
import { colors, dimens, Icon, sharedIcons, TextButton } from '@zed/shared';
import { icons } from '../assets/icons';
import { anyActiveNc, isCompletedAndDisabled, type CertificationDetails } from '../models';

type StatusIcon = 'default' | 'current' | 'completed' | 'nc';

const statusIcon = (s: StatusIcon) =>
  s === 'completed' ? icons.ic_status_completed : s === 'current' ? icons.ic_status_current : s === 'nc' ? icons.ic_status_nc : icons.ic_status_default;

export type CardState = {
  statusText: string;
  one: StatusIcon;
  two: StatusIcon | null;
  three: StatusIcon | null;
  four: StatusIcon;
  five: StatusIcon | null;
  overlay: boolean;
};

/**
 * CertificationStatusHandler.setCertificationStatus (MyCertificationsFragment.kt). `actionsHidden` is true when both
 * the apply button and the arrow are INVISIBLE, which shows the overlay first.
 */
/** 2026-11-14: the site step's name by the level's flow; null when the flow does not say (the old rule then). */
export function siteStepName(flow: string | null | undefined): string | null {
  return flow === 'Remote' || flow === 'DesktopRemote' ? 'Remote Assessment' : flow === 'Onsite' || flow === 'DesktopOnsite' ? 'Onsite Assessment' : null;
}

/** 2026-11-14: Remote only / Onsite only levels have no desktop step. */
export const hasDesktopStep = (flow: string | null | undefined) => flow !== 'Remote' && flow !== 'Onsite';

/** 2026-12-29: a certified level whose certificate no longer stands says so, as the portal does; else "Completed". */
export function completedText(details: CertificationDetails): string {
  switch (details.certificateStatus?.trim().toUpperCase()) {
    case 'UPGRADED':
      return 'Upgraded';
    case 'EXPIRED':
      return 'Expired';
    case 'SUSPENDED':
      return 'Suspended';
    case 'WITHDRAWN':
      return 'Withdrawn';
    default:
      return 'Completed';
  }
}

export function certificationCardState(
  details: CertificationDetails | null,
  isBronze: boolean,
  actionsHidden: boolean,
  flow?: string | null,
): CardState {
  const s: CardState = {
    statusText: 'Get Started',
    one: 'default',
    two: 'default',
    three: 'default',
    four: 'default',
    five: null,
    overlay: actionsHidden,
  };
  if (!details) return s;
  if (isBronze) {
    s.two = null;
    s.three = null;
    s.five = 'default';
    if (details.status === 3 || isCompletedAndDisabled(details)) {
      s.statusText = completedText(details);
      s.one = 'completed';
      s.five = 'completed';
      s.four = 'completed';
      s.overlay = isCompletedAndDisabled(details);
    } else if (details.status === 2) {
      s.statusText = 'Desktop Verification';
      s.one = 'completed';
      s.five = anyActiveNc(details) ? 'nc' : 'current';
    } else if (details.status === 1) {
      s.statusText = 'Basic Information & Document Upload';
      if (details.basicInformation != null && !details.finalSubmitDone) s.one = 'current';
      else if (details.finalSubmitDone) s.one = 'completed';
    }
    return s;
  }
  // 2026-11-14: a level without a desktop step shows no desktop dot, and its site step from the final submit on.
  const desktop = hasDesktopStep(flow);
  const site = siteStepName(flow);
  // 2026-12-18: a case taken as Desktop only (a Silver / Gold on the site scale: 4 certified) has no visit dot.
  const visit = flow !== 'Desktop';
  if (!desktop) s.two = null;
  if (!visit) s.three = null;
  if (details.status === 4 || isCompletedAndDisabled(details)) {
    s.one = s.four = 'completed';
    if (visit) s.three = 'completed';
    if (desktop) s.two = 'completed';
    s.statusText = completedText(details);
    s.overlay = isCompletedAndDisabled(details);
  } else if (details.status === 3) {
    s.one = 'completed';
    if (desktop) s.two = 'completed';
    s.statusText = site ?? (details.remoteStatus === '1' || details.remoteStatus === '2' ? 'Remote Assessment' : 'Onsite Assessment');
    s.three = anyActiveNc(details) ? 'nc' : 'current';
  } else if (details.status === 2) {
    s.one = 'completed';
    if (desktop) {
      s.statusText = 'Desktop Verification';
      // 2026-12-23: the NC of a Desktop only case of any level is the desktop's.
      if (!visit && anyActiveNc(details)) s.two = 'nc';
    } else {
      s.statusText = site ?? 'Onsite Assessment';
      s.three = 'current';
    }
  } else if (details.status === 1) {
    s.statusText = 'Basic Information & Document Upload';
    if (details.basicInformation != null && !details.finalSubmitDone) s.one = 'current';
    else if (details.finalSubmitDone) s.one = 'completed';
  }
  return s;
}

/** layout_certification_overview */
export function CertificationCard({
  title,
  titleColor,
  image,
  state,
  action,
  onApply,
  onOpen,
  onInfo,
  onDetails,
  showTitle = true,
  testID,
}: {
  title: string;
  titleColor: string;
  image: ImageSourcePropType;
  state: CardState;
  /** Which of the apply button / right arrow is visible ('none' = both invisible, 'gone' = both gone). */
  action: 'apply' | 'arrow' | 'none' | 'gone';
  onApply?: () => void;
  onOpen?: () => void;
  /** The white info icon at the right of the title strip (the current app's; opens the level's info dialog). */
  onInfo?: () => void;
  /** VIEW DETAILS under the steps (the current app's): the status popup; grey and inactive while the level has not started. */
  onDetails?: (() => void) | null;
  showTitle?: boolean;
  testID?: string;
}) {
  return (
    <View style={styles.wrapper} testID={testID}>
      {showTitle ? (
        <View style={[styles.title, { backgroundColor: titleColor }]}>
          <Text style={styles.titleText}>{title}</Text>
          {onInfo ? (
            <Pressable onPress={onInfo} hitSlop={12} testID={testID ? `${testID}-info` : undefined}>
              <Icon icon={icons.ic_info} size={20} />
            </Pressable>
          ) : null}
        </View>
      ) : null}
      <View style={[styles.card, onDetails !== undefined && styles.cardWithDetails]}>
        <View style={styles.cardBody}>
          <View style={styles.left}>
            <View style={styles.statusRow}>
              <Icon icon={icons.ic_arrow_orange} />
              <Text style={styles.statusText} numberOfLines={2} testID={testID ? `${testID}-status` : undefined}>
                {state.statusText}
              </Text>
            </View>
            <PageStatus state={state} />
            {onDetails !== undefined ? (
              <Pressable onPress={onDetails ?? undefined} disabled={!onDetails} hitSlop={8} testID={testID ? `${testID}-details` : undefined}>
                <Text style={[styles.details, !onDetails && { color: colors.labelColor }]}>VIEW DETAILS</Text>
              </Pressable>
            ) : null}
          </View>
          <Image source={image} style={styles.optionIcon} resizeMode="contain" />
          <View style={styles.divider} />
          <View style={styles.actionBox}>
            {action === 'apply' ? <TextButton title="APPLY" onPress={() => onApply?.()} testID={testID ? `${testID}-apply` : undefined} /> : null}
            {action === 'arrow' ? (
              <Pressable onPress={onOpen} style={{ padding: dimens.padding2 }} testID={testID ? `${testID}-open` : undefined}>
                <Icon icon={sharedIcons.ic_forward_arrow} />
              </Pressable>
            ) : null}
            {action === 'none' ? <View style={{ minWidth: 72 }} /> : null}
          </View>
        </View>
        {state.overlay ? <View style={styles.overlay} /> : null}
      </View>
    </View>
  );
}

/** layout_page_status: the four steps (or Bronze's three) on a 2 dp track. */
function PageStatus({ state }: { state: CardState }) {
  return (
    <View style={styles.pageStatus}>
      <View style={styles.track} />
      <View style={styles.statusIcons}>
        <Icon icon={statusIcon(state.one)} />
        {state.two ? <Icon icon={statusIcon(state.two)} /> : null}
        {state.five ? <Icon icon={statusIcon(state.five)} /> : null}
        {state.three ? <Icon icon={statusIcon(state.three)} /> : null}
        <Icon icon={statusIcon(state.four)} />
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  wrapper: { paddingVertical: dimens.padding2 },
  title: {
    flexDirection: 'row',
    alignItems: 'center',
    marginHorizontal: dimens.padding2,
    padding: dimens.padding3,
    borderTopLeftRadius: dimens.padding1,
    borderTopRightRadius: dimens.padding1,
    overflow: 'hidden',
  },
  titleText: { flex: 1, color: colors.white, fontSize: 14, fontWeight: 'bold' },
  card: {
    height: 110,
    marginHorizontal: dimens.padding2,
    marginBottom: dimens.padding2,
    backgroundColor: colors.white,
    borderRadius: 4,
    elevation: 2,
  },
  cardWithDetails: { height: 140 },
  details: { color: colors.appColor, fontWeight: 'bold', fontSize: dimens.textSize14, letterSpacing: 1.2, paddingHorizontal: dimens.padding2 },
  cardBody: { flex: 1, flexDirection: 'row', paddingVertical: dimens.padding1 },
  left: { flex: 1 },
  statusRow: { flexDirection: 'row', alignItems: 'center', padding: dimens.padding2 },
  statusText: { color: colors.orange, fontWeight: 'bold', marginLeft: dimens.padding1, flex: 1, fontSize: dimens.textSize },
  pageStatus: { margin: dimens.padding1, padding: dimens.padding1, justifyContent: 'center' },
  track: { position: 'absolute', left: 16, right: 16, height: 2, backgroundColor: colors.progressBarColor },
  statusIcons: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center' },
  optionIcon: { width: 64, height: 90, margin: dimens.padding1 },
  divider: { width: 1, backgroundColor: colors.lightGrey },
  actionBox: { justifyContent: 'center', alignItems: 'center' },
  overlay: { ...StyleSheet.absoluteFill, backgroundColor: '#FFFFFFAA', borderRadius: 4 },
});
