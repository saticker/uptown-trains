// Minimal GTFS-Realtime decoder plus the "next uptown trains" logic.
// No dependencies: it reads only the protobuf fields this app needs.

// Every station reads all three: a train can be rerouted onto another line's tracks
// (e.g. the E running on the 6 Av line) and still appears only in its own line's feed.
export const FEEDS = {
  ace: 'https://api-endpoint.mta.info/Dataservice/mtagtfsfeeds/nyct%2Fgtfs-ace',
  bdfm: 'https://api-endpoint.mta.info/Dataservice/mtagtfsfeeds/nyct%2Fgtfs-bdfm',
  nqrw: 'https://api-endpoint.mta.info/Dataservice/mtagtfsfeeds/nyct%2Fgtfs-nqrw',
};

// GTFS stop IDs (N suffix = northbound / uptown platform).
// Parent station ID: drop the N/S platform suffix.
export const station = (stopId) => stopId?.replace(/[NS]$/, '') ?? null;

export const STOPS = {
  SIXTH_57: 'B10N',   // 57 St (6 Av) — M (was F before the 2025 F/M swap)
  SEVENTH_57: 'R14N', // 57 St–7 Av — N Q R W
  LEX_63: 'B08N',     // Lexington Av/63 St — M Q
};

// ---- protobuf wire-format reader ----
class Reader {
  constructor(buf, start = 0, end = buf.length) {
    this.buf = buf; this.pos = start; this.end = end;
  }
  varint() {
    let result = 0, mult = 1, b;
    do {
      if (this.pos >= this.end) throw new Error('Truncated varint');
      b = this.buf[this.pos++];
      result += (b & 0x7f) * mult; // avoids 32-bit overflow for int64 timestamps
      mult *= 128;
    } while (b & 0x80);
    return result;
  }
  bytes() {
    const len = this.varint();
    const start = this.pos;
    this.pos += len;
    if (this.pos > this.end) throw new Error('Truncated field');
    return [start, this.pos];
  }
  skip(wireType) {
    if (wireType === 0) this.varint();
    else if (wireType === 1) this.pos += 8;
    else if (wireType === 2) this.bytes();
    else if (wireType === 5) this.pos += 4;
    else throw new Error('Unsupported wire type ' + wireType);
  }
  // Calls fn(fieldNumber, wireType) for each field, with `this` set to the reader.
  // Returning false from fn skips the field.
  each(fn) {
    while (this.pos < this.end) {
      const key = this.varint();
      const field = Math.floor(key / 8), wt = key & 7;
      if (fn.call(this, field, wt) === false) this.skip(wt);
    }
  }
}

const utf8 = new TextDecoder();
const str = (buf, [s, e]) => utf8.decode(buf.subarray(s, e));
const sub = (buf, [s, e]) => new Reader(buf, s, e);

function stopTimeEvent(buf, range) {
  let time = null;
  sub(buf, range).each(function (f, wt) {
    if (f === 2 && wt === 0) time = this.varint();
    else return false;
  });
  return time;
}

function stopTimeUpdate(buf, range) {
  const u = { stopId: null, arrival: null, departure: null };
  sub(buf, range).each(function (f, wt) {
    if (f === 4 && wt === 2) u.stopId = str(buf, this.bytes());
    else if (f === 2 && wt === 2) u.arrival = stopTimeEvent(buf, this.bytes());
    else if (f === 3 && wt === 2) u.departure = stopTimeEvent(buf, this.bytes());
    else return false;
  });
  return u;
}

function tripDescriptor(buf, range) {
  const t = { tripId: null, routeId: null };
  sub(buf, range).each(function (f, wt) {
    if (f === 1 && wt === 2) t.tripId = str(buf, this.bytes());
    else if (f === 5 && wt === 2) t.routeId = str(buf, this.bytes());
    else return false;
  });
  return t;
}

function tripUpdate(buf, range) {
  const tu = { trip: null, stops: [] };
  sub(buf, range).each(function (f, wt) {
    if (f === 1 && wt === 2) tu.trip = tripDescriptor(buf, this.bytes());
    else if (f === 2 && wt === 2) tu.stops.push(stopTimeUpdate(buf, this.bytes()));
    else return false;
  });
  return tu;
}

// Returns { timestamp, trips: [{ tripId, routeId, stops: [{stopId, arrival, departure}] }] }
export function decodeFeed(input) {
  const buf = input instanceof Uint8Array ? input : new Uint8Array(input);
  const out = { timestamp: null, trips: [] };
  new Reader(buf).each(function (f, wt) {
    if (f === 1 && wt === 2) { // header
      sub(buf, this.bytes()).each(function (hf, hwt) {
        if (hf === 3 && hwt === 0) out.timestamp = this.varint();
        else return false;
      });
    } else if (f === 2 && wt === 2) { // entity
      sub(buf, this.bytes()).each(function (ef, ewt) {
        if (ef === 3 && ewt === 2) {
          const tu = tripUpdate(buf, this.bytes());
          out.trips.push({ tripId: tu.trip?.tripId, routeId: tu.trip?.routeId, stops: tu.stops });
        } else return false;
      });
    } else return false;
  });
  return out;
}

const when = (s) => s.arrival ?? s.departure;

// Next trains calling at `stopId`, optionally only those that later call at `viaStopId`.
export function nextTrains(feed, stopId, { viaStopId = null, now = Date.now() / 1000, count = 2 } = {}) {
  const results = [];
  for (const trip of feed.trips) {
    const i = trip.stops.findIndex((s) => s.stopId === stopId);
    if (i < 0) continue;
    const t = when(trip.stops[i]);
    if (t == null || t < now - 30) continue; // allow a train that is just pulling in
    let viaTime = null;
    if (viaStopId) {
      const via = trip.stops.slice(i + 1).find((s) => s.stopId === viaStopId);
      if (!via) continue;
      viaTime = when(via);
    }
    results.push({
      routeId: trip.routeId, tripId: trip.tripId, time: t, viaTime,
      destStopId: trip.stops[trip.stops.length - 1].stopId,
      nextStopId: trip.stops[i + 1]?.stopId ?? null,
    });
  }
  results.sort((a, b) => a.time - b.time);
  return results.slice(0, count);
}
