package main

// Ago counts trading sessions from the live quote to the previous high.
// The two flags describe the indicators independently of the selected mode.
type Divergence struct {
	Ago                int
	Peak, PrevDIF, DIF float64
	PrevRSI, RSI       float64
	MACD, RSIWeak      bool
}

// detectDivergence treats price as a provisional daily close. Pass only
// completed, forward-adjusted closes in chronological order. No quote from
// today's session is ever appended to the history or used as a second bar.
func detectDivergence(closes []float64, price float64, lookback int, mode string) (Divergence, bool) {
	n := len(closes)
	// Even the oldest possible peak needs a full 26 bars, including itself.
	if lookback < 5 || lookback > 120 || n < lookback+25 || !(price > 0 && price <= 1e7) {
		return Divergence{}, false
	}
	switch mode {
	case "macd", "rsi", "either", "both":
	default:
		return Divergence{}, false
	}

	// Reject the common non-breakout case before computing either oscillator.
	// Prefer the latest tied high so an old pullback cannot qualify a new peak.
	peak := n - 1
	for i := n - 1; i >= n-lookback; i-- {
		if !(closes[i] > 0 && closes[i] < price) {
			return Divergence{}, false
		}
		if closes[i] > closes[peak] {
			peak = i
		}
	}
	if n-peak < 3 || closes[peak-1] > closes[peak] {
		return Divergence{}, false
	}
	low := closes[peak+1]
	for _, x := range closes[peak+2:] {
		low = min(low, x)
	}
	if low > closes[peak]*0.99 {
		return Divergence{}, false
	}

	d := Divergence{Ago: n - peak, Peak: closes[peak]}
	fast, slow := closes[0], closes[0]
	if !(fast > 0 && fast <= 1e7) {
		return Divergence{}, false
	}
	var gain, loss float64
	for i := 1; i <= n; i++ {
		x := price
		if i < n {
			x = closes[i]
			if !(x > 0 && x <= 1e7) {
				return Divergence{}, false
			}
		}
		fast += (x - fast) * (2.0 / 13)
		slow += (x - slow) * (2.0 / 27)
		delta := x - closes[i-1]
		up, down := max(delta, 0), max(-delta, 0)
		// Wilder RSI(14) starts with a simple average of 14 daily changes.
		if i <= 14 {
			gain += up / 14
			loss += down / 14
		} else {
			gain = (13*gain + up) / 14
			loss = (13*loss + down) / 14
		}
		if i == peak || i == n {
			rsi := 50.0
			if gain+loss > 0 {
				rsi = 100 * gain / (gain + loss)
			}
			if i == peak {
				d.PrevDIF, d.PrevRSI = fast-slow, rsi
			} else {
				d.DIF, d.RSI = fast-slow, rsi
			}
		}
	}
	// Noise filters are application choices, not part of the indicator formulas.
	// DIF has price units, so scale its minimum drop to the reference price.
	d.MACD = d.PrevDIF > 0 && d.PrevDIF-d.DIF >= d.Peak*0.0005
	d.RSIWeak = d.PrevRSI-d.RSI >= 2
	switch mode {
	case "macd":
		return d, d.MACD
	case "rsi":
		return d, d.RSIWeak
	case "both":
		return d, d.MACD && d.RSIWeak
	default:
		return d, d.MACD || d.RSIWeak
	}
}
