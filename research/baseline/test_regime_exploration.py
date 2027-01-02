import unittest
from array import array
from unittest.mock import patch

import regime_exploration as r


def minute_data(n=600):
    start=r.HALVES[0][1]
    return tuple(array("q", seq) for seq in (range(start,start+n*60,60),
                 [100]*n,[110]*n,[90]*n,[100]*n,[33]*n))


class RegimeTests(unittest.TestCase):
    def test_fixed_signal_families_and_no_single_bar_warmup(self):
        history=tuple([r.Bar(100,120,80,100)]*8+[r.Bar(100,105,95,100)]*8)
        self.assertEqual(r.signals(history[:-1],r.Bar(100,110,95,109)),{})
        self.assertEqual(r.signals(history,r.Bar(100,110,95,109))[r.FAMILIES[0]],1)
        self.assertEqual(r.signals(history,r.Bar(100,200,100,199))[r.FAMILIES[1]],-1)
        self.assertEqual(r.signals(history,r.Bar(100,125,80,95))[r.FAMILIES[3]],-1)
        trend=tuple(r.Bar(100+i*8,110+i*8,100+i*8,108+i*8) for i in range(16))
        self.assertEqual(r.signals(trend,r.Bar(225,225,216,216))[r.FAMILIES[2]],1)

    def test_entry_after_complete_candle_and_no_lookahead(self):
        data=minute_data()
        start=data[0][0]
        obs=list(r.opportunities(data,start,start+600*60))
        self.assertEqual(obs[0][:2],(255,start+255*60))
        # Changing entry and future bars must not change the first signal.
        data[1][255]=200
        self.assertEqual(list(r.opportunities(data,start,start+600*60))[0],obs[0])

    def test_missing_minute_resets_warmup(self):
        data=minute_data()
        for col in data:
            del col[240]
        start=data[0][0]
        obs=list(r.opportunities(data,start,start+600*60))
        self.assertTrue(all(t>=start+510*60 for _,t,_ in obs))

    def test_greedy_cost_direction_and_tail_exclusions(self):
        data=minute_data()
        start=data[0][0]
        data[1][270]=200
        data[5][255]=40
        data[5][270]=60
        found={r.FAMILIES[0]:1,r.FAMILIES[1]:-1}
        with patch.object(r,"opportunities",return_value=iter([(255,start+255*60,found),
                     (260,start+260*60,found),(590,start+590*60,found)])):
            result=r.evaluate(data,start,start+600*60,33)
        long=next(x for x in result if x["strategy"]==r.FAMILIES[0] and x["minutes"]==15)
        short=next(x for x in result if x["strategy"]==r.FAMILIES[1] and x["minutes"]==15)
        self.assertEqual(long["observations"],1)
        self.assertEqual(long["excluded_overlap"],1)
        self.assertEqual(long["excluded_gap_tail_day"],1)
        self.assertEqual(long["mean_net_2x_points"],20)
        self.assertEqual(short["mean_net_2x_points"],-220)

    def test_split_cold_start_and_exit_never_crosses(self):
        data=minute_data()
        start=data[0][0]
        obs=list(r.opportunities(data,start+300*60,start+600*60))
        self.assertEqual(obs[0][1],start+555*60)
        found={r.FAMILIES[0]:1}
        with patch.object(r,"opportunities",return_value=iter([(290,start+290*60,found)])):
            results=r.evaluate(data,start,start+300*60,33)
        res=next(x for x in results if x["strategy"]==r.FAMILIES[0] and x["minutes"]==15)
        self.assertEqual(res["observations"],0)
        self.assertEqual(res["excluded_gap_tail_day"],1)


if __name__=="__main__":
    unittest.main()
