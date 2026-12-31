import csv
import gzip
import hashlib
import io
import json
import unittest
from dataclasses import replace
from datetime import datetime, timedelta, timezone

import prospective_quality as q


def schedule():
    return tuple(q.DaySchedule(q.START + timedelta(days=i),
                               (q.Session(0, 2, 120),) if i % 7 < 5 else (),
                               "a"*64) for i in range(182))


def encode(obj):
    return json.dumps(obj).encode()


def dump(h, week, *, modify_rows=lambda r: r, modify_manifest=lambda m: None,
         modify_spec=lambda c: None):
    start = q.START + timedelta(weeks=week)
    end = start + timedelta(days=7)
    stamp = lambda d: d.isoformat()+"T00:00:00+00:00"
    actual = lambda t: datetime.fromtimestamp(t, timezone.utc).strftime("%Y-%m-%dT%H:%M:%S")
    rows = [[q._epoch(start + timedelta(days=i)) + minute*60, 100, 110, 90, 105, 5, 33, 0]
            for i in range(5) for minute in range(2)]
    rows = modify_rows(rows)
    f = io.StringIO(newline="")
    w = csv.writer(f, lineterminator="\n")
    w.writerow(q.HEADER)
    w.writerows(rows)
    payload = gzip.compress(f.getvalue().encode(), mtime=0)
    source = {"server": q.SERVER, "account": "demo"}
    generated = stamp(end + timedelta(days=1))
    m = {"schema_version": 1, "source": source, "instrument": h[0], "broker_symbol": h[1],
         "file": f"{h[0]}_M1_{start:%Y%m%d}_{end:%Y%m%d}.csv.gz", "dataset": "bars",
         "timeframe": "M1", "price_unit": "points", "time_basis": "broker_server_time",
         "columns": list(q.HEADER), "requested_from": stamp(start), "requested_to": stamp(end),
         "generated_at": generated, "point": "0.01", "rows": len(rows),
         "first_time": actual(rows[0][0]) if rows else None, "last_time": actual(rows[-1][0]) if rows else None,
         "sha256": hashlib.sha256(payload).hexdigest()}
    c = {"schema_version": 1, "source": source.copy(), "generated_at": generated,
         "specification": {"instrument": h[0], "broker_symbol": h[1], "account_currency": "EUR",
                           "digits": 2, "point": "0.01", "tick_size": "0.01", "contract_size": "100",
                           "volume_min": "0.01", "volume_step": "0.01", "volume_max": "10",
                           "profit_currency": "USD", "margin_currency": "USD"}}
    modify_manifest(m)
    modify_spec(c)
    return q.WeekExport(encode(m), encode(c), payload)


class QualityTests(unittest.TestCase):
    def setUp(self):
        self.schedules = {h: schedule() for h in q.HYPOTHESES}
        self.exports = {h: {i: dump(h, i) for i in range(26)} for h in q.HYPOTHESES}

    def inspect(self):
        return q.inspect_collection(self.schedules, self.exports)

    def test_full_calendar_and_no_authorization_or_outcomes(self):
        report = self.inspect()
        self.assertEqual(report["status"], "mechanical_checks_passed")
        self.assertEqual(len(report["markets"]), 2)
        for market in report["markets"]:
            self.assertEqual(sum(len(w["days"]) for w in market["weeks"]), 182)
            self.assertEqual(market["weeks"][0]["days"][5]["expected_minutes"], 0)
            self.assertEqual(market["weeks"][0]["days"][0]["observed_minutes"], 2)
        for key in ("registration_verified", "calendar_evidence_verified", "cost_evidence_verified",
                    "provenance_verified", "fixed_end_verified", "execution_authorized"):
            self.assertIs(report[key], False)
        for name in ("net_points", "profit", "signed_points", "open", "close"):
            self.assertNotIn('"'+name+'"', json.dumps(report))

    def test_missing_not_closure_and_unexpected_closed_day(self):
        def rows(r):
            r.pop(0)
            t = q._epoch(q.START + timedelta(days=5))
            r.append([t,100,110,90,105,5,33,0])
            return r
        self.exports[q.GOLD][0] = dump(q.GOLD, 0, modify_rows=rows)
        report = self.inspect()
        self.assertEqual(report["status"], "quality_review_required")
        days = report["markets"][0]["weeks"][0]["days"]
        self.assertEqual(days[0]["missing_minutes"], 1)
        self.assertEqual(days[5]["unexpected_minutes"], 1)

    def test_zero_spread_requires_review(self):
        def rows(r):
            r[0][6] = 0
            return r
        self.exports[q.BTC][0] = dump(q.BTC, 0, modify_rows=rows)
        result = self.inspect()
        self.assertEqual(result["status"], "quality_review_required")
        self.assertEqual(result["markets"][1]["weeks"][0]["days"][0]["zero_spread_minutes"], 1)

    def test_incomplete_family_or_week_rejected(self):
        del self.exports[q.BTC][25]
        with self.assertRaises(ValueError):
            self.inspect()
        del self.schedules[q.BTC]
        with self.assertRaises(ValueError):
            self.inspect()

    def test_bad_calendar_closed_evidence_and_dst_overlap(self):
        rows = list(schedule())
        rows[5] = replace(rows[5], evidence_sha256="")
        with self.assertRaises(ValueError):
            q.calendar(tuple(rows))
        rows = list(schedule())
        rows[0] = replace(rows[0], sessions=(q.Session(0, 2, 120), q.Session(1, 3, 120)))
        with self.assertRaises(ValueError):
            q.calendar(tuple(rows))
        rows[0] = replace(rows[0], sessions=(q.Session(0, 2, 120), q.Session(2, 4, 180)))
        with self.assertRaises(ValueError):
            q.calendar(tuple(rows))
        self.schedules[q.BTC] = tuple(replace(d, sessions=tuple(replace(s, utc_offset_minutes=180)
                                                               for s in d.sessions)) for d in schedule())
        with self.assertRaises(ValueError):
            self.inspect()

    def test_hash_metadata_and_contract_change(self):
        original = self.exports[q.GOLD][0]
        self.exports[q.GOLD][0] = replace(original, payload=original.payload + b"x")
        with self.assertRaises(ValueError):
            self.inspect()
        for change in (lambda m: m.update(broker_symbol="XAUUSD"),
                       lambda m: m.update(requested_from="2026-12-31T00:00:00+00:00"),
                       lambda m: m.update(rows=99), lambda m: m.update(first_time=None),
                       lambda m: m.update(generated_at="2027-01-11T00:00:00+00:00"),
                       lambda m: m["source"].update(account="real")):
            self.exports[q.GOLD][0] = dump(q.GOLD, 0, modify_manifest=change)
            with self.assertRaises(ValueError):
                self.inspect()
        self.exports[q.GOLD][0] = original
        self.exports[q.GOLD][1] = dump(q.GOLD, 1, modify_spec=lambda c: c["specification"].update(contract_size="101"))
        with self.assertRaises(ValueError):
            self.inspect()

    def test_bad_bar_boundary_duplicate_and_ohlc(self):
        h = q.GOLD
        for mutation in (lambda r: [r[0], *r], lambda r: [r[1], r[0], *r[2:]],
                         lambda r: [[r[0][0]+1, *r[0][1:]], *r[1:]],
                         lambda r: [[r[0][0], 120, *r[0][2:]], *r[1:]],
                         lambda r: [[r[0][0]-60, *r[0][1:]], *r[1:]],
                         lambda r: [[*r[0][:6], -1, 0], *r[1:]]):
            self.exports[h][0] = dump(h, 0, modify_rows=mutation)
            with self.assertRaises(ValueError):
                self.inspect()


if __name__ == "__main__":
    unittest.main()
