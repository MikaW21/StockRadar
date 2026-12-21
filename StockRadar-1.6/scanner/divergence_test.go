package main

import (
	"math"
	"slices"
	"testing"
)

// A synthetic ten-day rally to 120 followed by a pullback and recovery.
func divSeries(scatter, dip, step float64, ago int) []float64 {
	closes := make([]float64, 40, 70)
	for i := range closes {
		closes[i] = 100
		if i%2 == 0 {
			closes[i] += scatter
		}
	}
	for i := 1; i <= 10; i++ {
		closes = append(closes, float64(100+2*i))
	}
	for i := 0; i < ago-1; i++ {
		closes = append(closes, dip+float64(i)*step)
	}
	return closes
}

func TestDivergenceModesAndValues(t *testing.T) {
	for _, tc := range []struct {
		name                  string
		closes                []float64
		ago                   int
		prevDIF, dif, prevRSI float64
		rsi                   float64
		macd, weak            bool
	}{
		{"both", divSeries(0, 112, 1, 9), 9, 4.489760882, 4.228398318, 100, 76.233170372, true, true},
		{"only RSI", divSeries(0, 116, 2, 3), 3, 4.489760882, 4.965240619, 100, 82.258260017, false, true},
		{"only DIF", divSeries(4, 117, 0.25, 13), 13, 3.900165446, 3.577219381, 66.340293817, 66.395409673, true, false},
		{"RSI drop too small", divSeries(6, 112, 1, 9), 9, 3.605367728, 3.641985654, 61.830376841, 61.341561734, false, false},
	} {
		t.Run(tc.name, func(t *testing.T) {
			before := slices.Clone(tc.closes)
			for mode, want := range map[string]bool{
				"macd": tc.macd, "rsi": tc.weak, "both": tc.macd && tc.weak, "either": tc.macd || tc.weak,
			} {
				got, hit := detectDivergence(tc.closes, 120.4, 20, mode)
				if hit != want || got.MACD != tc.macd || got.RSIWeak != tc.weak || got.Ago != tc.ago || got.Peak != 120 ||
					math.Abs(got.PrevDIF-tc.prevDIF) > 1e-8 || math.Abs(got.DIF-tc.dif) > 1e-8 ||
					math.Abs(got.PrevRSI-tc.prevRSI) > 1e-8 || math.Abs(got.RSI-tc.rsi) > 1e-8 {
					t.Fatalf("%s hit=%t result=%+v", mode, hit, got)
				}
			}
			if !slices.Equal(tc.closes, before) {
				t.Fatal("mutated previous closes")
			}
		})
	}
}

func TestDivergenceBreakoutAndPullback(t *testing.T) {
	closes := divSeries(0, 112, 1, 9)
	for _, px := range []float64{0, 119, 120, math.NaN(), math.Inf(1)} {
		if _, hit := detectDivergence(closes, px, 20, "either"); hit {
			t.Fatal("not a valid new high", px)
		}
	}
	if _, hit := detectDivergence(closes, 120.4, 9, "both"); !hit {
		t.Fatal("first day of lookback was excluded")
	}
	if _, hit := detectDivergence(closes, 120.4, 8, "either"); hit {
		t.Fatal("used an older peak outside the window")
	}
	if _, hit := detectDivergence(divSeries(0, 118.8, 0.6, 3), 120.4, 20, "rsi"); !hit {
		t.Fatal("exactly 1% pullback should count")
	}
	tied := slices.Clone(closes)
	tied[len(tied)-2] = 120
	for name, samples := range map[string][]float64{
		"recent tied high": tied,
		"no separation":    divSeries(0, 112, 0, 2),
		"tiny dip":         divSeries(0, 118.81, 0.5, 3),
		"short history":    closes[len(closes)-44:],
		"empty":            nil,
	} {
		if _, hit := detectDivergence(samples, 120.4, 20, "either"); hit {
			t.Fatal(name)
		}
	}
}

func TestDivergenceInvalidInput(t *testing.T) {
	closes := divSeries(0, 112, 1, 9)
	if _, hit := detectDivergence(closes, 120.4, 20, "other"); hit {
		t.Fatal("invalid mode")
	}
	for _, n := range []int{-1, 0, 4, 121, math.MaxInt} {
		if _, hit := detectDivergence(closes, 120.4, n, "either"); hit {
			t.Fatal("invalid lookback", n)
		}
	}
	for _, idx := range []int{0, 10, len(closes) - 1} {
		for _, bad := range []float64{-1, 0, math.NaN(), math.Inf(1)} {
			samples := slices.Clone(closes)
			samples[idx] = bad
			if _, hit := detectDivergence(samples, 120.4, 20, "either"); hit {
				t.Fatal("invalid sample", idx, bad)
			}
		}
	}
}
