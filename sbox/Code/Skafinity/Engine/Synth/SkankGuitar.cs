using System;

namespace Skafinity;

/// <summary>
/// The ska skank chop as a plucked electric guitar: a Karplus-Strong string per chord tone, played
/// into a clean amp and a speaker cabinet. Every function here is pure: it writes into a buffer the
/// caller owns and reads nothing else, so the result depends only on its arguments.
///
/// A skank is a chord struck and then choked by the fretting hand lifting off the strings, so a
/// string has two decays: the ring while it is held and the much faster, darker one once it is
/// released. The strings the hand only touches are struck too, and sound as a dead thud under the
/// chord.
/// </summary>
static class SkankGuitar
{
	/// <summary>Ring time (T60, seconds) of a fretted string held down, at its fundamental.</summary>
	const float HeldT60 = 1.2f;
	/// <summary>The string's first <see cref="PromptTime"/> seconds ring at <see cref="PromptT60"/>
	/// before settling to <see cref="HeldT60"/>.</summary>
	const float PromptT60 = 0.25f, PromptTime = 0.03f;
	/// <summary>Ring time once the fretting hand lifts: the finger damps the string within about a
	/// tenth of a second, and the damping is heavier on the high harmonics.</summary>
	const float MutedT60 = 0.09f;
	/// <summary>A string struck under a resting finger: a pitched thud, not a note.</summary>
	const float DeadT60 = 0.035f;
	/// <summary>Loop low-pass coefficient while held, released and dead: how much faster the
	/// harmonics die than the fundamental.</summary>
	const float HeldDamp = 0.12f, MutedDamp = 0.35f, DeadDamp = 0.55f;
	/// <summary>Where the pick strikes, as a fraction of the string from the bridge.</summary>
	const float PickAt = 0.12f;
	/// <summary>The pick's noise against the string's shape, at a medium stroke.</summary>
	const float PickNoise = 0.35f;
	/// <summary>The two pickups a Strat's in-between position sums (bridge and middle), as a fraction
	/// of the vibrating length from the bridge. Their two comb filters are the "quack".</summary>
	const float BridgePickup = 0.063f, MiddlePickup = 0.16f;
	/// <summary>The cabinet: a 12" speaker's low corner, its top roll-off (a resonant pair, then a
	/// second pair past it for the cone's steep break-up above).</summary>
	const float CabLow = 90f, CabHigh = 5000f, CabQ = 0.9f, CabTop = 6000f;
	/// <summary>How sharply the pickup rings at its resonance.</summary>
	const float PickupQ = 2.2f;

	/// <summary>An upstroke crossing the strings, per string, in seconds: a fast chop, high string
	/// first.</summary>
	const float StrumStep = 0.0035f;
	/// <summary>The muted strings under the chord the pick also crosses, in semitones below the
	/// lowest chord tone, and how hard they sound against a fretted string.</summary>
	static readonly int[] DeadStrings = { 9, 16 };
	const float DeadLevel = 2.2f;
	/// <summary>The pick's scrape across the strings, against one fretted string.</summary>
	const float ScrapeLevel = 0.15f;
	/// <summary>Ring-out past a chop's release before the buffer is cut, seconds.</summary>
	const float ChopTail = 0.4f;

	/// <summary>The length of the buffer <see cref="Chop"/> returns: every string of the stroke
	/// and the tail after the hand lifts.</summary>
	public static int Length( int[] offs, int[] holds, int sr )
	{
		int span = 0;
		for ( int k = 0; k < offs.Length; k++ ) span = Math.Max( span, offs[k] + holds[k] );
		int strings = offs.Length + DeadStrings.Length;
		return span + strings * Math.Max( 1, (int)(StrumStep * sr) ) + (int)(ChopTail * sr);
	}

	/// <summary>
	/// One chop, before the rig: the chord tones (<paramref name="offs"/> samples into the returned
	/// buffer, each held <paramref name="holds"/> samples at strike level <paramref name="amps"/>)
	/// struck in one upstroke, the muted strings under them, and the pick's scrape.
	/// <paramref name="hard"/> in 0..1 is the stroke's force. Returns the buffer and how much of it
	/// sounds.
	/// </summary>
	public static (float[] Buf, int Used) Chop( int[] offs, float[] freqs, int[] holds, float[] amps,
		float hard, int sr, uint seed )
	{
		int tones = freqs.Length;
		int step = Math.Max( 1, (int)(StrumStep * sr) );
		int strings = tones + DeadStrings.Length;
		float low = float.MaxValue, mean = 0f;
		for ( int k = 0; k < tones; k++ )
		{
			low = Math.Min( low, freqs[k] );
			mean += amps[k] / tones;
		}
		var buf = new float[Length( offs, holds, sr )];
		int used = 0;
		for ( int k = 0; k < tones; k++ )
		{
			// Upstroke: the highest string sounds first, and the hand lifts off them all at once.
			int rank = 0;
			for ( int j = 0; j < tones; j++ ) if ( freqs[j] > freqs[k] ) rank++;
			used = Math.Max( used, Pluck( buf, offs[k] + rank * step, sr, freqs[k], holds[k] - rank * step,
				amps[k], hard, seed + (uint)k * 7919u, false ) );
		}
		int s0 = int.MaxValue;
		for ( int k = 0; k < tones; k++ ) s0 = Math.Min( s0, offs[k] );
		for ( int d = 0; d < DeadStrings.Length; d++ )
		{
			float f = low * MathF.Pow( 2f, -DeadStrings[d] / 12f );
			used = Math.Max( used, Pluck( buf, s0 + (tones + d) * step, sr, f, 0, mean * DeadLevel, hard,
				seed + (uint)(tones + d) * 7919u, true ) );
		}
		Scrape( buf, s0, strings * step, sr, mean * ScrapeLevel, seed ^ 0x5bd1e995u );
		return (buf, Math.Min( used, buf.Length ));
	}

	/// <summary>
	/// Add one string to <paramref name="dst"/> from <paramref name="at"/>: struck at
	/// <paramref name="amp"/>, held for <paramref name="hold"/> samples, then released. A dead string
	/// (<paramref name="dead"/>) is damped from the start. <paramref name="hard"/> in 0..1 is how hard
	/// the pick hits, which is brightness as much as level. Returns the last index written + 1.
	/// </summary>
	static int Pluck( float[] dst, int at, int sr, float freq, int hold, float amp, float hard,
		uint seed, bool dead )
	{
		if ( freq <= 0f || at >= dst.Length ) return at;
		double period = sr / (double)freq;

		float t60 = dead ? DeadT60 : HeldT60;
		float damp = dead ? DeadDamp : HeldDamp;
		double g = LoopGain( freq, t60 );

		// The loop's total delay is one period: the integer line, the loss filter's phase delay and a
		// first-order allpass for the fraction. The loss filter's delay is taken at the HELD setting,
		// so a released string sags a few cents flat as it dies, as a damped real one does.
		double w = 2 * Math.PI / period;
		double lossDelay = Math.Atan( damp * Math.Sin( w ) / (1 - damp * Math.Cos( w )) ) / w;
		double rest = period - lossDelay;
		int len = Math.Max( 2, (int)Math.Floor( rest - 0.5 ) );
		double frac = rest - len;
		float apC = (float)((1 - frac) / (1 + frac));

		// The excitation fills the loop with one period: the string's shape the instant the pick
		// lets go (a triangle peaked at the strike point, whose harmonics fall as 1/k² with the
		// strike point's notches) plus the pick's own noise, brighter for a harder stroke.
		var line = new float[len];
		float hit = Math.Clamp( hard, 0f, 1f );
		float pickLp = 0.8f - 0.5f * hit;
		float grit = PickNoise * (0.5f + hit);
		int apex = Math.Clamp( (int)Math.Round( PickAt * len ), 1, len - 1 );
		float lp = 0f, mean = 0f;
		uint s = seed * 2654435761u + 0x9E3779B9u;
		for ( int i = 0; i < len; i++ )
		{
			s ^= s << 13; s ^= s >> 17; s ^= s << 5;
			float n = (s & 0xFFFFFF) / 8388608f - 1f;
			lp += (1f - pickLp) * (n - lp);
			float shape = i < apex ? i / (float)apex : (len - i) / (float)(len - apex);
			line[i] = shape + grit * lp;
			mean += line[i];
		}
		mean /= len;
		float e2 = 0f;
		for ( int i = 0; i < len; i++ ) { line[i] -= mean; e2 += line[i] * line[i]; }
		float norm = e2 > 0f ? amp / MathF.Sqrt( e2 / len ) : 0f;
		for ( int i = 0; i < len; i++ ) line[i] *= norm;

		int bTap = Math.Clamp( (int)Math.Round( BridgePickup * period ), 1, len - 1 );
		int mTap = Math.Clamp( (int)Math.Round( MiddlePickup * period ), 1, len - 1 );

		// After the release the loop gain and damping glide to the muted values over a few ms: a
		// finger settles onto a string, it does not switch it off.
		double gMute = LoopGain( freq, dead ? DeadT60 : MutedT60 );
		float dampMute = dead ? DeadDamp : MutedDamp;
		int glide = Math.Max( 1, sr / 300 );
		int releaseAt = dead ? 0 : Math.Max( 0, hold );
		double gStep = Math.Pow( gMute / g, 1.0 / glide );
		float dStep = (dampMute - damp) / glide;
		if ( dead ) { g = gMute; damp = dampMute; }
		// The prompt sound: for the first moments the string loses energy faster than it will once
		// it settles (the polarisation the pick drove into the top decays first).
		int prompt = dead ? 0 : Math.Min( releaseAt, (int)(PromptTime * sr) );
		double gHeld = g;
		if ( prompt > 0 ) g = LoopGain( freq, PromptT60 );

		// Runs until the string is inaudible; the threshold is relative to the strike.
		float floor = amp * 2e-4f;
		int maxLen = releaseAt + (int)(sr * 8 * (dead ? DeadT60 : MutedT60)) + len;
		int end = Math.Min( dst.Length, at + maxLen );
		int ptr = 0;
		float lossY = 0f, apX = 0f, apY = 0f, peakWin = 0f;
		int i0 = 0;
		for ( int i = at; i < end; i++, i0++ )
		{
			float y = line[ptr];
			// Pickups read the string at two points behind the bridge: a difference of the wave and
			// its reflection, i.e. a comb on each.
			int pb = ptr - bTap; if ( pb < 0 ) pb += len;
			int pm = ptr - mTap; if ( pm < 0 ) pm += len;
			float pick = (y - line[pb]) + 0.3f * (y - line[pm]);
			dst[i] += pick;

			if ( i0 == prompt && prompt < releaseAt ) g = gHeld;
			if ( i0 >= releaseAt && i0 < releaseAt + glide && !dead ) { g *= gStep; damp += dStep; }
			lossY = (float)g * ((1f - damp) * y + damp * lossY);
			float ap = apC * lossY + apX - apC * apY;
			apX = lossY; apY = ap;
			line[ptr] = ap;
			if ( ++ptr >= len ) ptr = 0;

			// Stop once a whole period past the release has stayed under the floor.
			float a = MathF.Abs( y );
			if ( a > peakWin ) peakWin = a;
			if ( ptr == 0 )
			{
				if ( i0 > releaseAt && peakWin < floor ) return i + 1;
				peakWin = 0f;
			}
		}
		return end;
	}

	/// <summary>The pick crossing the strings: a short burst of bright noise spread over the strum,
	/// added to <paramref name="dst"/> from <paramref name="at"/> for <paramref name="span"/> samples.</summary>
	static void Scrape( float[] dst, int at, int span, int sr, float amp, uint seed )
	{
		int n = span + sr / 400;
		float hp = 0f, prev = 0f;
		float a = (float)Math.Exp( -2 * Math.PI * 1800.0 / sr );
		uint s = seed * 2246822519u + 0x165667B1u;
		for ( int i = 0; i < n && at + i < dst.Length; i++ )
		{
			s ^= s << 13; s ^= s >> 17; s ^= s << 5;
			float x = (s & 0xFFFFFF) / 8388608f - 1f;
			hp = a * (hp + x - prev); prev = x;
			float env = i < span ? 1f : MathF.Exp( -(i - span) / (sr * 0.0008f) );
			dst[at + i] += hp * amp * env;
		}
	}

	/// <summary>
	/// The rig, in place over <c>x[0..n)</c>: the pickup's resonance at <paramref name="tone"/> Hz, a
	/// clean valve preamp (<paramref name="drive"/> 1 = linear), the cabinet, and the amp's bass cut
	/// (<paramref name="bite"/> Hz, 0 = off). A single-coil pickup is an inductance loaded by the
	/// cable and the tone control's capacitor, so it rings at a resonance and rolls off above it;
	/// turning the tone down moves that resonance down. That peak is the guitar's presence.
	/// </summary>
	public static void Rig( float[] x, int n, int sr, float tone, float drive, float bite )
	{
		float nyq = sr * 0.45f;
		var pickup = SkankBiquad.LowPass( sr, Math.Min( tone, nyq ), PickupQ );
		float dn = drive > 1f ? 1f / MathF.Tanh( drive ) : 1f;
		var hp = SkankBiquad.HighPass( sr, CabLow, 0.707f );
		var lpf = SkankBiquad.LowPass( sr, Math.Min( CabHigh, nyq ), CabQ );
		var top = SkankBiquad.LowPass( sr, Math.Min( CabTop, nyq ), 0.707f );
		float bA = bite > 0f ? (float)(1.0 / (1.0 + 2 * Math.PI * bite / sr)) : 0f;
		float bIn = 0f, bOut = 0f;
		for ( int i = 0; i < n; i++ )
		{
			float t = pickup.Run( x[i] );
			float v = drive > 1f ? MathF.Tanh( t * drive ) * dn : t;
			v = top.Run( lpf.Run( hp.Run( v ) ) );
			if ( bA > 0f ) { float o = bA * (bOut + v - bIn); bIn = v; bOut = o; v = o; }
			x[i] = v;
		}
	}

	/// <summary>Per-pass loop gain for a ring time of <paramref name="t60"/> seconds at
	/// <paramref name="freq"/>.</summary>
	static double LoopGain( float freq, float t60 ) => Math.Pow( 0.001, 1.0 / (freq * t60) );
}

/// <summary>A direct-form-I biquad from the RBJ cookbook
/// (https://www.w3.org/TR/audio-eq-cookbook/). Value type: each filter carries its own state.</summary>
struct SkankBiquad
{
	float b0, b1, b2, a1, a2, x1, x2, y1, y2;

	public static SkankBiquad LowPass( int sr, float hz, float q ) => Make( sr, hz, q, false );
	public static SkankBiquad HighPass( int sr, float hz, float q ) => Make( sr, hz, q, true );

	static SkankBiquad Make( int sr, float hz, float q, bool high )
	{
		double w = 2 * Math.PI * hz / sr, c = Math.Cos( w ), al = Math.Sin( w ) / (2 * q);
		double a0 = 1 + al;
		double k = high ? (1 + c) / 2 : (1 - c) / 2;
		return new SkankBiquad
		{
			b0 = (float)(k / a0), b1 = (float)((high ? -(1 + c) : 1 - c) / a0), b2 = (float)(k / a0),
			a1 = (float)(-2 * c / a0), a2 = (float)((1 - al) / a0),
		};
	}

	public float Run( float x )
	{
		float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
		x2 = x1; x1 = x; y2 = y1; y1 = y;
		return y;
	}
}
