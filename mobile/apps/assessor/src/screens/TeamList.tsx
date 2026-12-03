import React from 'react';
import { Linking, Pressable, StyleSheet, Text, View } from 'react-native';
import { useT } from '../content/texts';
import { memberRole, type TeamMember } from '../portfolio';
import { Avatar, Badge, C, z, ZIcon } from '../ui/zed';

/** The team of an assessment (team popup and the Reports rows): name, role, e-mail and phone. */
export function TeamList({ team }: { team: TeamMember[] }) {
  const t = useT();
  return (
    <>
      {team.map((m, i) => (
        <View key={`${m.assessorId ?? i}`} style={[st.member, i > 0 && st.memberDivider]}>
          <Avatar name={m.name ?? m.assessorId ?? '?'} size={44} />
          <View style={{ flex: 1, marginLeft: 12 }}>
            <Text style={z.title}>{m.name ?? m.assessorId}</Text>
            {memberRole(m, t) ? (
              <View style={{ flexDirection: 'row', marginVertical: 3 }}>
                <Badge label={memberRole(m, t)} tone="primary" small />
              </View>
            ) : null}
            {m.email ? (
              <Pressable style={z.rowCenter} onPress={() => Linking.openURL('mailto:' + m.email).catch(() => undefined)}>
                <ZIcon name="mail" size={12} color={C.tSecondary} />
                <Text style={st.memberText}>{m.email}</Text>
              </Pressable>
            ) : null}
            {m.mobile ? (
              <Pressable style={z.rowCenter} onPress={() => Linking.openURL('tel:' + m.mobile).catch(() => undefined)}>
                <ZIcon name="phone" size={12} color={C.tSecondary} />
                <Text style={st.memberText}>{m.mobile}</Text>
              </Pressable>
            ) : null}
          </View>
        </View>
      ))}
    </>
  );
}

export const teamStyles = StyleSheet.create({
  member: { flexDirection: 'row', paddingVertical: 10 },
  memberDivider: { borderTopColor: C.divider, borderTopWidth: 1 },
  memberText: { fontSize: 12, color: C.tSecondary, marginLeft: 6, flexShrink: 1 },
});

const st = teamStyles;
