import React, { useEffect } from 'react';
import { Image, Linking, Pressable, StyleSheet, Text, View } from 'react-native';
import { isNetworkAvailable, useNavigation, zedDevice } from '@zed/shared';
import { useSa } from '../app/context';
import { useT, type T } from '../content/texts';
import { formatDateTime } from '../portfolio';
import { C, Card, EmptyState, HeroHeader, images, ListRow, Page, SectionLabel, useBottomInset, z, ZIcon, ZScroll, type IconName } from '../ui/zed';

/** The web portal of this build's environment (https://zedv3.qci.org.in in production), shown without https://. */
export function webLogin(env: { baseUrl: string }): string {
  return env.baseUrl.replace(/^https?:\/\//, '').replace(/\/+$/, '');
}

const ICONS: Record<string, IconName> = { allotment: 'clipboard', reminder: 'bell', report: 'document', certificate: 'shield', nc: 'flag', sentBack: 'sync' };

// ------------------------------------------------------------------ 05 Notifications

/** New (redesign): what changed on the assessor's assessments (SA/Notifications). */
export function NotificationsScreen() {
  // 2026-12-04: the last item scrolls clear of the phone's navigation bar.
  const bottomInset = useBottomInset();
  const app = useSa();
  const nav = useNavigation();
  const t = useT();
  const list = app.notifications;

  useEffect(() => {
    isNetworkAvailable().then(online => {
      if (online) app.refreshNotifications().catch(() => undefined);
    });
  }, [app]);

  const markRead = (
    <Pressable onPress={() => app.markAllRead()} hitSlop={8} testID="notifications-mark-read" disabled={app.unreadCount === 0}>
      <Text style={[st.markRead, app.unreadCount === 0 && { opacity: 0.6 }]}>{t('notifications.markRead')}</Text>
    </Pressable>
  );

  return (
    <Page testID="notifications">
      <HeroHeader title={t('notifications.title')} onBack={() => nav.pop()} right={markRead} />
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]}>
        {list.map(n => {
          const unread = !app.isRead(n.id);
          return (
            <Card key={n.id} style={[st.note, unread && st.noteUnread]} testID={`notification-${n.id}`}>
              <View style={st.noteWell}>
                <ZIcon name={ICONS[n.type ?? ''] ?? 'bell'} size={18} color={C.primary} />
              </View>
              <View style={{ flex: 1 }}>
                <View style={z.rowBetween}>
                  <Text style={[z.title, { flex: 1 }]}>{n.title}</Text>
                  {unread ? <View style={st.dot} /> : null}
                </View>
                {n.text ? <Text style={[z.sub, { marginTop: 2 }]}>{n.text}</Text> : null}
                {n.date ? <Text style={[z.muted, { marginTop: 4 }]}>{formatDateTime(n.date)}</Text> : null}
              </View>
            </Card>
          );
        })}
        {list.length === 0 ? (
          <EmptyState icon="bell" headline={t('notifications.emptyHeadline')} lines={[t('notifications.emptyText')]} testID="notifications-empty" />
        ) : null}
      </ZScroll>
    </Page>
  );
}

// ------------------------------------------------------------------ 17 View profile

/** New (redesign): the profile, read-only on the phone (it is changed by the agency on the web). */
export function ViewProfileScreen() {
  // 2026-12-04: the last item scrolls clear of the phone's navigation bar.
  const bottomInset = useBottomInset();
  const app = useSa();
  const nav = useNavigation();
  const t = useT();
  const me = app.assessor;
  const rows: Array<[string, string | null | undefined]> = [
    [t('profile.assessorId'), me?.assessorId],
    [t('profile.name'), me?.name],
    [t('profile.email'), me?.email],
    [t('profile.mobile'), me?.mobile],
    [t('profile.assessorType'), me?.assessorType],
    [t('profile.certificateNo'), me?.certificateNo],
    [t('profile.sector'), me?.sectorActivity],
    [t('profile.agency'), me?.agencyName || me?.agencyId],
    [t('profile.levels'), me?.levels?.length ? me.levels.map(l => l.name || l.code).join(', ') : null],
  ];
  return (
    <Page testID="view-profile">
      <HeroHeader title={t('profile.title')} subtitle={me?.assessorId} onBack={() => nav.pop()} />
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]}>
        <Card>
          {rows
            .filter(([, v]) => !!v)
            .map(([label, value], i) => (
              <View key={label} style={[st.kv, i > 0 && st.divider]}>
                <Text style={z.muted}>{label}</Text>
                <Text style={[z.body, { marginTop: 2 }]}>{value}</Text>
              </View>
            ))}
        </Card>
        <Text style={[z.muted, { textAlign: 'center' }]}>
          {me?.agencyEmail ? t('profile.keptByAgencyWrite', { Email: me.agencyEmail }) : t('profile.keptByAgency')}
        </Text>
      </ZScroll>
    </Page>
  );
}

// ------------------------------------------------------------------ 19 Help & support

/**
 * 2026-12-02 (the user: "do not show email id … keep Connect ZED Team … page link configurable in admin"): the link opened
 * by Connect ZED Team is the Admin text help.connectLink (standard: the portal's Contact ZED query page); the row is hidden
 * when it is empty or not an http(s) address.
 */
export function connectLink(t: T, baseUrl: string): string | null {
  const url = t('help.connectLink', { Portal: baseUrl.replace(/\/+$/, '') });
  return /^https?:\/\/\S+$/i.test(url) ? url : null;
}

export function HelpScreen() {
  // 2026-12-04: the last item scrolls clear of the phone's navigation bar.
  const bottomInset = useBottomInset();
  const app = useSa();
  const nav = useNavigation();
  const t = useT();
  const me = app.assessor;
  const link = connectLink(t, app.portalEnvironment.baseUrl);
  return (
    <Page testID="help">
      <HeroHeader title={t('help.title')} onBack={() => nav.pop()} />
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]}>
        <SectionLabel label={t('help.agencyHeading')} />
        <Card style={{ paddingVertical: 4 }} testID="help-agency">
          <ListRow
            icon="users"
            title={me?.agencyName || me?.agencyId || t('help.notAvailable')}
            subtitle={t('help.agency')}
            last={!me?.agencyMobile && !me?.agencyEmail && !link}
            testID="help-agency-name"
          />
          {me?.agencyMobile ? (
            <ListRow icon="phone" title={me.agencyMobile} subtitle={t('help.mobile')} onPress={() => Linking.openURL('tel:' + me.agencyMobile).catch(() => undefined)} last={!me.agencyEmail && !link} testID="help-mobile" />
          ) : null}
          {/* 2026-12-04 (the product owner): the organisation's e-mail is shown again (it opens the mail app). */}
          {me?.agencyEmail ? (
            <ListRow icon="mail" title={me.agencyEmail} subtitle={t('help.email')} onPress={() => Linking.openURL('mailto:' + me.agencyEmail).catch(() => undefined)} last={!link} testID="help-email" />
          ) : null}
          {link ? (
            <ListRow icon="mail" title={t('help.connect')} subtitle={t('help.connectSubtitle')} onPress={() => Linking.openURL(link).catch(() => undefined)} last testID="help-connect" />
          ) : null}
        </Card>
      </ZScroll>
    </Page>
  );
}

// ------------------------------------------------------------------ 20 About

export function AboutScreen() {
  // 2026-12-04: the last item scrolls clear of the phone's navigation bar.
  const bottomInset = useBottomInset();
  const app = useSa();
  const nav = useNavigation();
  const info = zedDevice().getAppInfo();
  const t = useT();
  const lead = app.assessments.some(a => a.userType === 1);
  return (
    <Page testID="about">
      <HeroHeader title={t('about.title')} onBack={() => nav.pop()} />
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]}>
        <Image source={images.zedLogo} style={st.logo} resizeMode="contain" />
        <Text style={[z.sub, { textAlign: 'center' }]} testID="about-version">{t('about.version', { Version: info.versionName, Build: info.versionCode })}</Text>
        <SectionLabel label={t('about.whatIsZed.heading')} />
        <Card>
          <Text style={z.body}>{t('about.whatIsZed')}</Text>
        </Card>
        <SectionLabel label={t('about.role.heading')} />
        <Card>
          <Text style={z.body}>{lead ? t('about.role.lead') : t('about.role.co')}</Text>
        </Card>
        <Text style={st.footer}>{t('about.webLogin', { Host: webLogin(app.portalEnvironment) })}</Text>
        <Text style={st.footer}>{t('about.copyright', { Year: new Date().getFullYear() })}</Text>
      </ZScroll>
    </Page>
  );
}

const st = StyleSheet.create({
  markRead: { color: C.tInverse, fontWeight: '700', fontSize: 14 },
  note: { flexDirection: 'row', gap: 12 },
  noteUnread: { borderLeftColor: C.primary, borderLeftWidth: 4 },
  noteWell: { width: 36, height: 36, borderRadius: 10, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center' },
  dot: { width: 8, height: 8, borderRadius: 4, backgroundColor: C.accent, marginLeft: 8 },
  kv: { paddingVertical: 10 },
  divider: { borderTopColor: C.divider, borderTopWidth: 1 },
  logo: { width: 190, height: 190, alignSelf: 'center', marginBottom: 8 },
  footer: { textAlign: 'center', fontSize: 11, color: C.tMuted, marginTop: 8 },
});
