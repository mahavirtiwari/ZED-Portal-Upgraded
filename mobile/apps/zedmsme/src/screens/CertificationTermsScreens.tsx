import React, { useState } from 'react';
import { Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import {
  CheckBox,
  colors,
  dimens,
  htmlToPlain,
  Icon,
  isNetworkAvailable,
  ScreenFrame,
  shapes,
  useAppText,
  useNavigation,
  useRoute,
  useUi,
  ZedButton,
} from '@zed/shared';
import { icons } from '../assets/icons';
import { useMsme } from '../app/context';
import { openDocument } from '../components/documents';
import { RequirementVideoButton } from '../components/RequirementVideoButton';
import { ParameterBlock, RequirementCard, requirementNo } from '../components/RequirementCard';
import { certificationDetailsOf, type CertificationType } from '../models';
import { useLevelName } from '../levels';
import { EnterpriseCard } from './DashboardScreen';

type Params = { certificationType: CertificationType };

/** "Bronze Certification", or the own name of ZED-X or of a level the Admin added. */
function useTitle(type: CertificationType): string {
  return `${useLevelName(type)} Certification`;
}

/**
 * ComplianceFragment ("Undertaking of Compliances"), restored 2026-11-08 at the Admin's request: before Basic Information is
 * filled for the first time, the unit's card and the undertaking (Admin text app.msme.assessment.complianceUndertaking),
 * ACCEPT & PROCEED to the certification requirements. Nothing is sent to the server, as in the old app.
 */
export function ComplianceScreen() {
  const app = useMsme();
  const nav = useNavigation();
  const type = useRoute<Params>().params.certificationType;
  const undertaking = useAppText('app.msme.assessment.complianceUndertaking');
  // 2026-11-14: the headings are Admin texts too (Admin → Texts).
  const pageTitle = useAppText('app.msme.assessment.complianceUndertaking.title');
  const boxHeading = useAppText('app.msme.assessment.complianceUndertaking.heading');
  const title = useTitle(type);
  const msme = app.user?.MsmeDetails;

  return (
    <ScreenFrame title={title} backBar={{ zedId: msme?.ZedId, onBack: () => nav.pop() }} testID="compliance">
      <ScrollView contentContainerStyle={styles.page}>
        {pageTitle ? <Text style={styles.heading}>{htmlToPlain(pageTitle.html)}</Text> : null}
        {msme ? <EnterpriseCard details={msme} /> : null}
        {/* The Admin may switch the undertaking off (Admin → Texts): then no empty box. */}
        {undertaking ? (
          <View style={styles.section}>
            {boxHeading ? <Text style={styles.sectionHead}>{htmlToPlain(boxHeading.html)}</Text> : null}
            <Text style={styles.body} testID="compliance-text">
              {htmlToPlain(undertaking.html)}
            </Text>
          </View>
        ) : null}
        <ZedButton
          title="Accept & Proceed"
          onPress={() => nav.replace('CertificationRequirements', { certificationType: type })}
          testID="compliance-accept"
        />
      </ScrollView>
    </ScreenFrame>
  );
}

/**
 * CertificationRequirementsFragment, restored 2026-11-08: the level's parameters ("1. Leadership" with 1.1, 1.2 ...), Open PDF
 * (the ZED Model and Standard among the guidelines of My Documents), the checkbox (Admin text
 * app.msme.assessment.requirementsAccepted.checkbox) and SUBMIT to Basic Information. Nothing is sent to the server.
 */
export function CertificationRequirementsScreen() {
  const app = useMsme();
  const nav = useNavigation();
  const ui = useUi();
  const type = useRoute<Params>().params.certificationType;
  const details = certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, type);
  const checkboxText = useAppText('app.msme.assessment.requirementsAccepted.checkbox');
  const [accepted, setAccepted] = useState(false);
  const title = useTitle(type);
  const zedId = app.user?.MsmeDetails?.ZedId;

  const openPdf = async () => {
    if (!zedId || !(await isNetworkAvailable())) {
      ui.toast('Please connect to the Internet to open the document.', { long: true });
      return;
    }
    ui.showLoading();
    let path: string | null = null;
    let name = 'ZED Model and Standard';
    try {
      const r = await app.api.getMyDocuments(zedId);
      const guidelines = (r.Guidelines ?? []).filter(g => !!g.DocumentPath?.trim());
      // 2026-12-03: the portal lists the Certification Requirements PDF of each level (Level = the level's code); the one of
      // the level on screen first, else (an older portal) the ZED Model and Standard among the guidelines.
      const doc =
        guidelines.find(g => g.Level?.toLowerCase() === type.toLowerCase()) ??
        guidelines.find(g => /standard|model/i.test(g.DocumentName ?? '')) ??
        guidelines[0];
      if (doc) {
        path = doc.DocumentPath!.trim();
        name = doc.DocumentName ?? name;
      }
    } catch {
      path = null;
    } finally {
      ui.hideLoading();
    }
    if (path) await openDocument(app, ui, path, name);
    else ui.toast('The document is not available right now. Please see My Documents.', { long: true });
  };

  return (
    <ScreenFrame title={title} backBar={{ zedId, onBack: () => nav.pop() }} testID="requirements">
      <ScrollView contentContainerStyle={styles.page}>
        <Text style={styles.heading}>Certification Requirements</Text>
        {(details?.parameters ?? []).map((parameter, p) => {
          // 2026-12-03 (migration 0126): the parameter's "Shown as" number when the Admin set one, else its position as before.
          const major = parameter.shownAs?.trim() || String(p + 1);
          return (
            <ParameterBlock key={`${parameter.id}-${p}`} title={`${major}. ${parameter.label ?? ''}`} testID={`requirements-parameter-${p}`}>
              {/* 2026-12-20 (approved design): each requirement once, its number and name, its checkpoints inside it, with the
                  Admin's video (2026-11-08) in its head. */}
              {(parameter.requirements ?? []).map((requirement, r) => (
                <RequirementCard
                  key={`${requirement.id}-${r}`}
                  no={requirementNo(major, requirement.code, r)}
                  name={requirement.label}
                  checkpoints={(requirement.options ?? []).map((option, o) => ({ option, no: o + 1 }))}
                  tone="teal"
                  headRight={<RequirementVideoButton url={requirement.videoUrl} code={requirement.code} />}
                  testID={`requirement-${requirement.id}`}
                />
              ))}
            </ParameterBlock>
          );
        })}
        {/* 2026-12-20 (the user: "put color in the open PDF"): a filled teal button. */}
        <Pressable style={({ pressed }) => [styles.pdf, pressed && styles.pdfPressed]} onPress={openPdf} accessibilityRole="button" testID="requirements-pdf">
          <Text style={styles.pdfText}>Open PDF</Text>
          <Icon icon={icons.ic_external_link} tint={colors.white} />
        </Pressable>
        {/* Switched off by the Admin: no check box to tick. */}
        {checkboxText ? (
          <CheckBox label={htmlToPlain(checkboxText.html)} checked={accepted} onChange={setAccepted} testID="requirements-accept" />
        ) : null}
        <ZedButton
          title="Submit"
          onPress={() => {
            if (checkboxText && !accepted) {
              ui.toast('Please read and accept the terms');
              return;
            }
            nav.replace('BasicInformation', { certificationType: type });
          }}
          testID="requirements-submit"
        />
      </ScrollView>
    </ScreenFrame>
  );
}

const styles = StyleSheet.create({
  page: { padding: dimens.padding2, paddingBottom: dimens.padding2 * 4 },
  heading: { fontSize: 22, fontWeight: 'bold', color: colors.black, margin: dimens.padding1, marginBottom: dimens.padding2 },
  section: { ...shapes.greyOutlineRectangle, margin: dimens.padding1, padding: dimens.padding1, marginTop: dimens.padding2 },
  sectionHead: {
    backgroundColor: '#3A3B3D',
    color: colors.white,
    fontSize: 17,
    fontWeight: 'bold',
    paddingHorizontal: dimens.padding2,
    paddingVertical: dimens.padding2,
    borderRadius: 6,
  },
  body: { fontSize: dimens.textSize, color: colors.black, lineHeight: 24, padding: dimens.padding2 },
  pdf: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: '#39a7a0',
    borderRadius: 8,
    margin: dimens.padding1,
    marginTop: dimens.padding2 * 2,
    paddingVertical: dimens.padding3,
    paddingHorizontal: dimens.padding4,
  },
  pdfPressed: { opacity: 0.8 },
  pdfText: { fontSize: dimens.textSize, fontWeight: 'bold', color: colors.white, marginRight: dimens.padding2 },
});
