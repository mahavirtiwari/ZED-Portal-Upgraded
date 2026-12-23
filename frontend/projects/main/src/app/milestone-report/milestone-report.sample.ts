import type { MilestoneCheckpoint, MilestoneDetail, MilestoneRequirement } from './milestone-report.api';

/** Made-up data for the specs: one parameter; 1.1 with a No and a Yes checkpoint, 1.2 all Yes. */
export function sampleDetail(milestone: number): MilestoneDetail {
  const upTo = (...values: string[]) => values.slice(0, milestone);
  const checkpoint = (c: Partial<MilestoneCheckpoint>): MilestoneCheckpoint =>
    ({ number: '1.1.1', text: 'Policy displayed', points: [], results: [], gaps: [], remarks: [], actions: [], ...c });
  const requirement = (r: Partial<MilestoneRequirement>): MilestoneRequirement =>
    ({ number: '1.1', text: 'Quality policy', results: [], checkpoints: [], gaps: [], actions: [], days: '', technology: [], rationale: '', remarks: [], ...r });
  return {
    unit: {
      address: 'Plot 12, Sample Estate', latitude: '18.6298', longitude: '73.8478', udyam: 'UDYAM-XX-00-0000000', enterpriseType: 'Small Enterprise',
      nic: [], products: ['Shafts'], rawMaterials: [], exterior: null, contactName: 'Sample Owner', contactDesignation: 'Proprietor', existingBadge: null, badge: null,
    },
    organisation: 'Sample Consultancy', visitDays: ['2026-12-17', '2026-12-18'],
    team: [{ role: 'lead', name: 'Consultant One', days: ['2026-12-17'] }],
    events: [{ kind: 'open', date: '2026-12-17', time: '09:25', topic: '', text: 'Scope explained.', by: '', people: [{ label: 'Sample Owner', value: 'Proprietor' }] }],
    parameters: [{
      number: '1', name: 'Quality Management', exempted: false, results: upTo('Partial', 'Partial', 'Partial'),
      requirements: [
        requirement({
          results: upTo('Partial', 'Partial', 'Partial'), days: '45', technology: ['Digital display'], rationale: 'Seen by everyone',
          checkpoints: [
            checkpoint({ results: upTo('No', 'No', 'Partial'), gaps: ['Not displayed'], actions: [{ text: 'Display the policy', done: milestone === 1 ? null : false }, { text: 'Train supervisors', done: milestone === 1 ? null : true }] }),
            checkpoint({ number: '1.1.2', text: 'Policy written', results: upTo('Yes', 'Yes', 'Yes') }),
          ],
        }),
        requirement({ number: '1.2', text: 'Records', results: upTo('Yes', 'Yes', 'Yes'), checkpoints: [checkpoint({ number: '1.2.1', text: 'Records kept', results: upTo('Yes', 'Yes', 'Yes') })] }),
      ],
    }],
    figures: [], owner: null, closingRemarks: 'Plan agreed.',
    submitted: { name: 'Consultant One', date: '2026-12-18' }, checked: { name: 'Sample Consultancy', date: '2026-12-19' }, accepted: { name: 'Sample Owner', date: '2026-12-20' },
  };
}
