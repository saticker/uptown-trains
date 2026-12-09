// Builds a small GTFS-RT feed by hand and checks the decoder and filters.
import assert from 'node:assert/strict';
import { decodeFeed, nextTrains, STOPS, station } from './gtfs.js';
import { STATIONS } from './stations.js';
assert.equal(STATIONS.B08, 'Lexington Av/63 St');

// --- tiny protobuf encoder for the test ---
const varint = (n) => { const o = []; do { let b = n % 128; n = Math.floor(n / 128); if (n) b |= 128; o.push(b); } while (n); return o; };
const key = (f, wt) => varint(f * 8 + wt);
const vField = (f, n) => [...key(f, 0), ...varint(n)];
const lField = (f, bytes) => [...key(f, 2), ...varint(bytes.length), ...bytes];
const sField = (f, s) => lField(f, [...new TextEncoder().encode(s)]);

const stu = (stopId, t) => lField(2, [...sField(4, stopId), ...lField(2, vField(2, t)), ...lField(3, vField(2, t + 30))]);
const trip = (id, route, stops) => lField(2, [
  ...sField(1, id),
  ...lField(3, [...lField(1, [...sField(1, id), ...sField(5, route)]), ...stops.map(([s, t]) => stu(s, t)).flat()]),
]);

const now = 1_765_000_000; // > 2^31 to exercise int64 handling
const feedBytes = new Uint8Array([
  ...lField(1, [...sField(1, '1.0'), ...vField(3, now)]),
  // 6 Av line
  ...trip('F1', 'F', [['B10N', now + 600], ['B08N', now + 780]]),
  ...trip('F2', 'F', [['B10N', now + 120], ['B08N', now + 300]]),
  ...trip('F3', 'F', [['B10N', now + 900]]),
  ...trip('F0', 'F', [['B10N', now - 300]]),          // already gone
  ...trip('Fs', 'F', [['B10S', now + 60]]),           // downtown
  // Broadway line
  ...trip('N1', 'N', [['R14N', now + 60], ['R13N', now + 200]]),  // to Queens, skips Lex/63
  ...trip('Q1', 'Q', [['R14N', now + 240], ['B08N', now + 400]]),
  ...trip('Q2', 'Q', [['R14N', now + 840], ['B08N', now + 1000]]),
  ...trip('N2', 'N', [['R14N', now + 500], ['B08N', now + 660]]), // N via 2 Av line
  ...trip('Q3', 'Q', [['R14N', now + 1500], ['B08N', now + 1660]]),
]);

const feed = decodeFeed(feedBytes);
assert.equal(feed.timestamp, now);
assert.equal(feed.trips.length, 10);

const sixth = nextTrains(feed, STOPS.SIXTH_57, { now });
assert.deepEqual(sixth.map((t) => t.tripId), ['F2', 'F1']);
assert.equal(sixth[0].time, now + 120);
assert.equal(sixth[0].destStopId, 'B08N');
assert.equal(sixth[0].nextStopId, 'B08N');
assert.equal(sixth[1].nextStopId, 'B08N');
assert.equal(station('B08N'), 'B08');

const seventh = nextTrains(feed, STOPS.SEVENTH_57, { viaStopId: STOPS.LEX_63, now });
assert.deepEqual(seventh.map((t) => t.tripId), ['Q1', 'N2']);
assert.equal(seventh[0].viaTime, now + 400);

console.log('uptown: all checks passed');
