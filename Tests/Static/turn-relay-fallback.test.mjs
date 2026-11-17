import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const client = await readFile(new URL('../../Runtime/MediaSfuClient.cs', import.meta.url), 'utf8');

test('relay offer is read beside params from the raw createWebRtcTransport acknowledgment', () => {
  assert.match(
    client,
    /ParseWebRtcTransportAck\(acknowledgmentPayload, "CreateWebRtcTransport"\);[\s\S]{0,300}MediaSfuIceRelayOffer\.FromTransportAcknowledgment\(acknowledgmentPayload\)/,
  );
  assert.match(client, /transport\.IceRelaySignalling = BuildIceRelaySignalling\(session\)/);
});

test('relay restart and report go to the socket that owns the transport', () => {
  assert.match(client, /EmitWithAckAsync = \(eventName, payload, cancellationToken\) =>\s*EmitSocketEventWithAckAsync\(session,/);
  assert.match(client, /EmitAsync = \(eventName, payload, cancellationToken\) =>\s*SendSocketEventAsync\(session,/);
});

test('blocked-network message is shown once per media socket', () => {
  assert.match(
    client,
    /Interlocked\.Exchange\(ref session\.NetworkBlockedNoticeShown, 1\) != 0[\s\S]{0,200}PublishError\("NetworkBlocked", MediaSfuIceRelayFallback\.NetworkBlockedMessage\)/,
  );
});

test('no public option forces the relay or changes the wait', () => {
  assert.doesNotMatch(client, /public[^\n]*(IceRelayMode|IceRelayAfterMs|ForceRelay|RelayAfter)/);
});
