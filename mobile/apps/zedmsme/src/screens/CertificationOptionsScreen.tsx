import React from 'react';
import { Linking, ScrollView, View } from 'react-native';
import {
  BackBar,
  colors,
  dimens,
  htmlToPlain,
  isAppTokenRefused,
  isToday,
  ScreenFrame,
  sharedIcons,
  shapes,
  useAppText,
  useNavigation,
  useRoute,
  useUi,
} from '@zed/shared';
import { icons } from '../assets/icons';
import { images } from '../assets/images';
import { useOpenDrawer } from '../app/AppDrawer';
import { useMsme } from '../app/context';
import { CertificationCard, certificationCardState } from '../components/CertificationCard';
import { ClickableOption } from '../components/ClickableOption';
import { openDocument, plainText, withRenewedSignIn } from '../components/documents';
import { SyncAllButton } from '../components/SyncAllButton';
import {
  anyActiveNc,
  certificationDetailsOf,
  isAnyCertificationCompleted,
  isSurveillanceNcActive,
  parsedSurveillanceDate,
  certificationLabel,
  caseFlowOf,
  isDesktopLevel,
  isLegacyLevel,
  Status,
  type CertificationType,
} from '../models';
import { useSiteTourOffered } from './SiteTourScreen';
import { levelDisplayName, publicLevel, v4LevelImage } from '../levels';

/** CertificationOptionsFragment */
export function CertificationOptionsScreen() {
  const app = useMsme();
  const nav = useNavigation();
  const ui = useUi();
  const openDrawer = useOpenDrawer('dashboard');
  const type = useRoute<{ certificationType: CertificationType }>().params.certificationType;
  const status = app.user?.MsmeDetails?.msmeStatus ?? null;
  const details = certificationDetailsOf(status, type);
  const alert = (message: string) => ui.alert('Alert', message, [{ text: 'OK' }], false);
  // Admin text app.msme.certification.readOnly (the legacy wording until the server's arrives).
  const readOnlyText = useAppText('app.msme.certification.readOnly');
  const READ_ONLY_MESSAGE = readOnlyText ? htmlToPlain(readOnlyText.html) : '';
  const open = (url: string) => Linking.openURL(url).catch(() => ui.toast('No suitable application found to perform this action'));

  /**
   * 2026-11-15 "View Report" (the legacy "Download Report" had no click listener): the report is a page of the portal, built
   * from the live data; the portal hands out its address signed for 10 minutes, opened in the browser (Download PDF there).
   */
  const onReport = async () => {
    ui.showLoading();
    try {
      // 2026-12-01: a refused token renews the sign-in once and asks again; it never signs the user out.
      const r = await withRenewedSignIn(app, () => app.api.getReportLink(type));
      if (String(r.status) === '1' && r.url) await Linking.openURL(r.url);
      else alert(r.errorMessage?.trim() || 'The report is available once the certification is complete.');
    } catch (e) {
      if (isAppTokenRefused(e)) alert(plainText(app, 'app.msme.report.signInAgain'));
      else ui.toast(plainText(app, 'app.msme.report.openFailed'));
    } finally {
      ui.hideLoading();
    }
  };

  const onBasicInfo = () => {
    if (details?.status != null && details.status >= 2) {
      alert(READ_ONLY_MESSAGE);
    } else if (details?.basicInformation?.status === Status.SUBMITTED) {
      if (details.finalSubmitDone) alert(READ_ONLY_MESSAGE);
      else nav.push('Evidences', { certificationType: type });
    } else {
      // 2026-11-08: first the undertaking of compliances and the certification requirements, as in the old app.
      nav.push('Compliance', { certificationType: type });
    }
  };

  const ncActive = details ? anyActiveNc(details) : null;
  const showCertificate = !!details?.certificate?.trim();
  const showReport = !!details?.report?.trim();
  const showIncentives = (status ? isAnyCertificationCompleted(status) : false) && !!details?.incentives?.trim();
  const showRemote = details?.remoteStatus === '1';
  // Only the surveillance round's NC replies (status "3"): status "1", the surveillance itself, is the desktop
  // assessor's data entry in the ZED Surveillance app.
  const showSurveillanceNc = details ? isSurveillanceNcActive(details) : false;
  // 2026-12-30 (rule 59): a remote surveillance: the unit takes the site tour's pictures (asked quietly for a certified level).
  const showSurveillanceTour = useSiteTourOffered(type, true, showCertificate);
  const surveillanceTourText = useAppText('app.msme.siteTour.surveillanceOption');
  // ZED-X and (2026-11-08) the levels the Admin added: the Admin's logo and name.
  const image =
    type === 'Bronze'
      ? images.bronze
      : type === 'Silver'
        ? images.silver
        : type === 'Gold'
          ? images.gold
          : v4LevelImage(type, app.levels, url => app.api.levelLogoUrl(url));
  const name = levelDisplayName(type, app.levels, status);
  // Redesigned 2026-11-07: the steps in the level's colour.
  const tint = type === 'Bronze' ? colors.bronze : type === 'Silver' ? '#8E9499' : type === 'Gold' ? '#B89A3E' : colors.appColorDark;

  return (
    <ScreenFrame title={!isLegacyLevel(type) ? `${name} Certification` : certificationLabel(type)} onMenu={openDrawer} headerRight={<SyncAllButton />}>
      <View style={{ flex: 1, backgroundColor: colors.white }}>
        <BackBar zedId={app.user?.MsmeDetails?.ZedId} onBack={() => nav.pop()} />
        <ScrollView contentContainerStyle={{ margin: dimens.padding1 }}>
          <CertificationCard
            title=""
            titleColor={colors.bronze}
            showTitle={false}
            image={image}
            action="gone"
            state={{ ...certificationCardState(details, isDesktopLevel(type, status), false, caseFlowOf(status, type, publicLevel(app.levels, type)?.assessmentFlow)), overlay: false }}
            testID="options-card"
          />
          <ClickableOption
            label="Basic Information & Document Upload"
            description="Fill in your unit's details and upload the documents."
            tint={tint}
            left={icons.ic_basic_info_doc_upload}
            right={icons.ic_forward_arrow}
            onPress={onBasicInfo}
            testID="option-basic-info"
          />
          {ncActive !== false ? (
            <ClickableOption
              label="Non-conformances"
              left={images.ic_non_conformance}
              right={icons.ic_forward_arrow}
              style={shapes.ncRectangle}
              overlay={ncActive !== true}
              onPress={() => nav.push('NonConformances', { certificationType: type })}
              testID="option-nc"
            />
          ) : null}
          {showCertificate ? (
            <ClickableOption
              label="Certificate Download"
              description={`Your ${name} certificate.`}
              tint={tint}
              left={icons.ic_basic_info_doc_upload}
              right={icons.ic_download}
              // The certificate's address is no public file in V4: downloaded with the sign-in token (Msme/AppDocument).
              onPress={() => openDocument(app, ui, details!.certificate!.trim(), `${name} Certificate`)}
              testID="option-certificate"
            />
          ) : null}
          {showReport ? (
            <ClickableOption
              label="View Report"
              description="Your assessment report; save it as a PDF from the page."
              tint={tint}
              left={icons.ic_basic_info_doc_upload}
              right={icons.ic_external_link}
              onPress={onReport}
              testID="option-report"
            />
          ) : null}
          {showIncentives ? (
            <ClickableOption
              label="Incentives"
              description="Incentives you can apply for."
              tint={tint}
              left={icons.ic_incentives}
              right={icons.ic_external_link}
              onPress={() => open(details!.incentives!)}
              testID="option-incentives"
            />
          ) : null}
          {showRemote ? (
            <ClickableOption
              label="Remote Assessment"
              description="Join your remote assessment."
              tint={tint}
              right={sharedIcons.ic_forward_arrow}
              onPress={() => nav.push('RemoteAssessmentInitial', { certificationType: type })}
              testID="option-remote"
            />
          ) : null}
          {showSurveillanceTour ? (
            <ClickableOption
              label={surveillanceTourText ? htmlToPlain(surveillanceTourText.html) : 'Surveillance: Site Tour'}
              description={plainText(app, 'app.msme.siteTour.surveillanceOptionHint')}
              tint={tint}
              right={sharedIcons.ic_forward_arrow}
              onPress={() => nav.push('SiteTour', { certificationType: type, isSurveillance: true })}
              testID="option-surveillance-tour"
            />
          ) : null}
          {showSurveillanceNc ? (
            <ClickableOption
              label="Surveillance Assessment"
              right={icons.ic_forward_arrow}
              style={shapes.ncRectangle}
              onPress={() => {
                if (isToday(parsedSurveillanceDate(details!))) nav.push('NonConformances', { certificationType: type, isSurveillance: true });
                else alert('This module will be activated on the scheduled assessment date only');
              }}
              testID="option-surveillance"
            />
          ) : null}
        </ScrollView>
      </View>
    </ScreenFrame>
  );
}
