import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const client = await readFile(new URL('../../Runtime/MediaSfuClient.cs', import.meta.url), 'utf8');
const headless = await readFile(new URL('../../Runtime/MediaSfuHeadless.cs', import.meta.url), 'utf8');
const sample = await readFile(
  new URL('../../Samples~/BasicRoomFlow/Runtime/MediaSfuBasicRoomFlow.cs', import.meta.url),
  'utf8',
);
const packageManifest = JSON.parse(
  await readFile(new URL('../../package.json', import.meta.url), 'utf8'),
);
const readme = await readFile(new URL('../../README.md', import.meta.url), 'utf8');

test('legacy host leave remains backward compatible', () => {
  assert.match(
    client,
    /LeaveRoomAsync\(CancellationToken cancellationToken = default\)[\s\S]*?LeaveRoomAsync\(endRoomOnHostExit: true, cancellationToken\)/,
  );
});

test('host can leave without ending and explicit end always ends', () => {
  assert.match(client, /LeaveRoomAsync\(\s*bool endRoomOnHostExit,[\s\S]*?endRoomOnHostExit/);
  assert.match(
    client,
    /EndMeetingAsync\(CancellationToken cancellationToken = default\)[\s\S]*?\["endRoomOnHostExit"\]\s*=\s*true/,
  );
  assert.match(sample, /LeaveRoomWithoutEndingFromInspector/);
  assert.match(sample, /LeaveRoomAsync\(endRoomOnHostExit: false\)/);
});

test('headless controller exposes deterministic media and lifecycle surfaces', () => {
  assert.match(headless, /IReadOnlyList<MediaSfuHeadlessTrack> AllAudioTracks/);
  assert.match(headless, /ResolveParticipantMedia\(/);
  assert.match(headless, /GetAllAudioTracks\(\)/);
  assert.match(headless, /LeaveRoomAsync\(\s*bool endRoomOnHostExit,/);
  assert.match(headless, /EndMeetingAsync\(CancellationToken cancellationToken = default\)/);
});

test('preview package and platform boundary are explicit', () => {
  assert.equal(packageManifest.version, '0.1.0-preview.3');
  assert.match(readme, /Android remote-video texture rendering is not included in this preview/);
  assert.match(readme, /MEDIA_RUNTIME_CHECKLIST\.md/);
});
