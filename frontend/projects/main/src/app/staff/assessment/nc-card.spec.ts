import { Checkpoint } from './checkpoint-dialog';
import { CpEvidence } from './cp-card';
import { NcCheckpointReply, checkpointReply, ncCardReply, ncReplyPhotos } from './nc-card';

// 2026-12-21: the ZED MSME app replies to an NC per checkpoint (live photos and a comment).
describe('NC checkpoint replies', () => {
  const cp = (optionCode: string): Checkpoint => ({
    id: 1, requirementId: 11, optionCode, text: 'Policy displayed', actions: [], evidences: [], desktop: null, site: null, baseline: null, review1: null, review2: null,
  });
  const reply = (over: Partial<NcCheckpointReply> = {}): NcCheckpointReply => ({
    ncCount: 1, sectionCode: '1', requirementCode: '2', optionCode: '1', comment: 'Done', repliedOn: null,
    photos: [{ url: '/f/1.jpg', takenAt: '2026-12-20T10:15:00', latitude: 28.6, longitude: 77.2 }], ...over,
  });
  const row = { SectionCode: ' 1 ', RequirementCode: '2' };

  it('matches by round, the requirement codes and the checkpoint code (trimmed, case ignored, "01" = "1")', () => {
    const list = [reply({ ncCount: 2, comment: 'round 2' }), reply({ sectionCode: 'A1', comment: 'other section' }), reply({ optionCode: '01 ', comment: 'mine' })];
    expect(checkpointReply(list, row, cp('1'), 1)?.comment).toBe('mine');
    expect(checkpointReply(list, row, cp('1'), 2)?.comment).toBe('round 2');
    expect(checkpointReply(list, row, cp('2'), 1)).toBeUndefined();
    expect(checkpointReply([reply({ sectionCode: 'a1', optionCode: 'b' })], { SectionCode: 'A1', RequirementCode: '2' }, cp('B'), 1)).toBeDefined();
    expect(checkpointReply(undefined, row, cp('1'), 1)).toBeUndefined();
    expect(checkpointReply(list, undefined, cp('1'), 1)).toBeUndefined();
  });

  it('shows the photos as numbered pictures with where and when they were taken', () => {
    const [p] = ncReplyPhotos(reply(), { lat: 28.6, lng: 77.2 });
    expect(p.name).toBe('Photo 1');
    expect(p.photo).toBe(true);
    expect(p.url).toBe('/f/1.jpg');
    expect(p.place).toContain('28.60000, 77.20000');
    expect(p.time).not.toBe('');
  });

  it('puts its own photos and comment first, keeps the requirement files tagged; without one keeps the requirement reply', () => {
    const files: CpEvidence[] = [{ name: 'Reply.pdf', detail: 'Sent', url: '/f/r.pdf', photo: false }];
    const own = ncCardReply(reply({ comment: ' Board put up ' }), files, 'Requirement comment', null);
    expect(own.evidence.map((e) => e.name)).toEqual(['Photo 1', 'Reply.pdf']);
    expect(own.evidence[1].tags).toEqual(['All checkpoints of the requirement']);
    expect(own.comment).toBe('Board put up');
    const old = ncCardReply(undefined, files, 'Requirement comment', null);
    expect(old.evidence).toBe(files);
    expect(old.comment).toBe('Requirement comment');
  });
});
