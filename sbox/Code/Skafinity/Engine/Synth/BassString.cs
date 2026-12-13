using System;

namespace Skafinity;

// A plucked bass string: a digital waveguide (extended Karplus-Strong) with the pluck and the
// pickup placed on the string, a frequency-dependent loss in the loop, and the pickup/amp/cab or
// the upright's body after it.
//
// Part of the MusicGen engine — see MusicGen.cs.

/// <summary>One bass instrument and the way it is played. Every field is a physical quantity, so a
/// value reads against the instrument rather than against the filter that realises it.</summary>
readonly struct BassString
{
	/// <summary>Pluck point, as a fraction of the string from the bridge. Its comb is what makes a
	/// pick at the bridge thin and a finger over the neck round.</summary>
	public readonly float Pluck;
	/// <summary>Width of the release, ms, at full force and at the softest touch: a fingertip is a
	/// wide, soft edge and a pick a sharp one, and a light touch is wider still. The width is the
	/// note's top end before any filter.</summary>
	public readonly float EdgeMs, SoftEdgeMs;
	/// <summary>Magnetic pickup point, fraction of the string from the bridge; 0 for an upright,
	/// which radiates through its body rather than a pickup.</summary>
	public readonly float Pickup;
	/// <summary>Ring time (-60 dB), seconds, of the fundamental and of a partial at 1 kHz. A string
	/// loses its top first; the two together set the loop's low-pass.</summary>
	public readonly float T60, T60Khz;
	/// <summary>The pickup's resonance into the cable and tone pot, or the cab's top: a resonant
	/// low-pass. The vibe's BASS TONE knob scales it.</summary>
	public readonly float ToneHz, ToneQ;
	/// <summary>An upright's body: it radiates little below its lowest air/wood resonance, which
	/// is why a pizz low E is mostly its second and third partials. 0 for a solid body.</summary>
	public readonly float BodyHz;
	/// <summary>Amp drive before the cab (tanh; 1 is clean). The vibe's BASS DRIVE knob scales it.</summary>
	public readonly float Drive;
	/// <summary>Noise at the release, relative to the string, and how long it lasts: a pick's
	/// scrape, or an upright's string slapping the fingerboard.</summary>
	public readonly float Click, ClickMs;

	/// <summary>This instrument with the vibe's tone and drive knobs applied, as multipliers.</summary>
	public BassString Tuned( float toneMul, float driveMul ) => new( Pluck, EdgeMs, SoftEdgeMs, Pickup,
		T60, T60Khz, ToneHz * toneMul, ToneQ, BodyHz, 1f + (Drive - 1f) * driveMul, Click, ClickMs );

	public BassString( float pluck, float edgeMs, float softEdgeMs, float pickup, float t60,
		float t60Khz, float toneHz, float toneQ, float bodyHz, float drive, float click, float clickMs )
	{
		Pluck = pluck; EdgeMs = edgeMs; SoftEdgeMs = softEdgeMs; Pickup = pickup;
		T60 = t60; T60Khz = t60Khz; ToneHz = toneHz; ToneQ = toneQ; BodyHz = bodyHz;
		Drive = drive; Click = click; ClickMs = clickMs;
	}

	// A fretting hand lifting off the string, or a palm resting on it at the bridge. Both take the
	// top out faster than the body of the note.
	const float ReleaseT60 = 0.07f, ReleaseT60Khz = 0.025f;
	const float MutedT60 = 0.22f, MutedT60Khz = 0.035f;
	const float ReleaseRampSec = 0.004f;   // how long the hand takes to land on the string
	const float TailSec = 0.10f;           // rendered past the note-off, ~-85 dB at ReleaseT60

	/// <summary>Samples a note sounds past its length.</summary>
	public static int Tail( int sr ) => (int)(TailSec * sr);

	/// <summary>One plucked note. Pure: every input is an argument and the scratch is local, so
	/// notes render independently in any order. Computes from the note's own start and writes
	/// only within [<paramref name="clipFrom"/>, <paramref name="clipTo"/>).</summary>
	/// <param name="touch">How hard the string is played, 0..1: the release edge and the click.</param>
	/// <param name="bendSemis">Start offset that glides to pitch over <paramref name="bendTime"/>
	/// seconds, and <paramref name="scoopSemis"/> a hump over the attack: the same gestures, on the
	/// same windows, as <c>RenderEvent</c> gives a patch.</param>
	public void Render( float[] bufL, float[] bufR, float gL, float gR, int start, int dur, float freq,
		float amp, float touch, bool muted, float bendSemis, float bendTime, float scoopSemis, int sr,
		int clipFrom, int clipTo )
	{
		if ( dur <= 0 || amp <= 0f || freq <= 0f ) return;
		int end = Math.Min( Math.Min( bufL.Length, clipTo ), start + dur + Tail( sr ) );
		if ( end <= clipFrom ) return;
		touch = Math.Clamp( touch, 0f, 1f );

		// The delay line: one period, plus room for a glide that starts up to two semitones flat.
		float period = sr / freq;
		int size = 1;
		while ( size < period * 1.3f + 8 ) size <<= 1;
		var line = new float[size];
		int mask = size - 1;

		LoopFilter( freq, muted ? MutedT60 : T60, muted ? MutedT60Khz : T60Khz, sr, out float g, out float a );
		LoopFilter( freq, ReleaseT60, ReleaseT60Khz, sr, out float gOff, out float aOff );
		float loopDelay = PhaseDelay( a, freq, sr );

		// The release: a raised-cosine step, minus itself one pluck-distance later. Integrated
		// (a step rather than a pulse) because the pickup reads the string's velocity while the
		// pluck sets its shape, so partials fall as 1/k under the two combs.
		int edge = Math.Max( 2, (int)((EdgeMs + SoftEdgeMs * (1f - touch)) * 0.001f * sr) );
		int pluckLag = Math.Max( 1, (int)MathF.Round( Pluck * period ) );
		int exciteEnd = pluckLag + edge;
		int pickLag = Pickup > 0f ? Math.Max( 1, (int)MathF.Round( Pickup * period ) ) : 0;
		var hist = new float[Math.Max( 1, pickLag )];

		// Pickup/tone low-pass and the body's high-pass: Chamberlin SVFs, clamped below sr/6 to stay
		// stable at the low rates the diagnostics render at.
		float tf = (float)(2 * Math.Sin( Math.PI * Math.Min( ToneHz, sr * 0.16f ) / sr ));
		float tq = 1f / Math.Max( 0.5f, ToneQ );
		float bf = BodyHz > 0f ? (float)(2 * Math.Sin( Math.PI * Math.Min( BodyHz, sr * 0.16f ) / sr )) : 0f;
		float tLow = 0, tBand = 0, bLow = 0, bBand = 0, cLow = 0, cBand = 0;
		// The cab after a driven amp: fixed, because it is the speaker rather than the player.
		float cf = (float)(2 * Math.Sin( Math.PI * Math.Min( CabHz, sr * 0.16f ) / sr ));
		float drive = Math.Max( 0.05f, Drive );
		bool driven = drive > 1.01f;
		float driveNorm = driven ? 1f / MathF.Tanh( drive ) : 1f;   // a full-scale string stays full scale
		float dcR = 1f - (float)(2 * Math.PI * 20.0 / sr), dcX = 0, dcY = 0;
		uint noise = unchecked( (uint)start * 2654435761u ^ (uint)(freq * 977f) ) | 1u;
		int clickLen = Math.Max( 1, (int)(ClickMs * 0.001f * sr) );
		float click = Click * (0.4f + 0.6f * touch);
		// The noise is a string scraping or slapping wood, not a hiss: its top is a few kHz.
		float clickK = 1f - MathF.Exp( -2f * MathF.PI * ClickHz / sr ), clickLp = 0f;

		int bt = bendSemis != 0f && bendTime > 0f ? Math.Min( dur, Math.Max( 1, (int)(bendTime * sr) ) ) : 0;
		int scoopSpan = Math.Min( dur, Math.Max( 1, (int)(0.16f * sr) ) );
		int ramp = Math.Max( 1, (int)(ReleaseRampSec * sr) );
		float gNow = g, aNow = a;
		float lp = 0f;
		int w = 0;

		for ( int i = 0; start + i < end; i++ )
		{
			// Pitch: the delay the wave travels this sample.
			float semis = 0f;
			if ( i < bt ) { float u = i / (float)bt; semis += bendSemis * (1f - u * u * (3f - 2f * u)); }
			if ( scoopSemis != 0f && i < scoopSpan ) semis += scoopSemis * MathF.Sin( i / (float)scoopSpan * MathF.PI );
			float d = semis != 0f ? period * MathF.Pow( 2f, -semis / 12f ) : period;
			d = Math.Clamp( d - loopDelay, 2f, size - 4 );

			if ( i >= dur )
			{
				float k = Math.Min( 1f, (i - dur + 1) / (float)ramp );
				gNow = g + (gOff - g) * k; aNow = a + (aOff - a) * k;
			}

			// Cubic Hermite read d samples back.
			float rp = w - d;
			int i1 = (int)MathF.Floor( rp );
			float fr = rp - i1;
			float y0 = line[(i1 - 1) & mask], y1 = line[i1 & mask], y2 = line[(i1 + 1) & mask], y3 = line[(i1 + 2) & mask];
			float c1 = 0.5f * (y2 - y0), c2 = y0 - 2.5f * y1 + 2f * y2 - 0.5f * y3, c3 = 0.5f * (y3 - y0) + 1.5f * (y1 - y2);
			float back = ((c3 * fr + c2) * fr + c1) * fr + y1;

			// One-pole loss: the whole string's damping, lumped at the bridge.
			lp = (1f - aNow) * back + aNow * lp;
			float y = gNow * lp;
			if ( i < exciteEnd ) y += Step( i, edge ) - Step( i - pluckLag, edge );
			line[w & mask] = y;
			w++;

			// Pickup: the string's motion at the pickup point is the wave minus its reflection.
			float s;
			if ( pickLag > 0 )
			{
				int hp = i % hist.Length;
				s = y - hist[hp];
				hist[hp] = y;
			}
			else s = y;

			tBand += tf * (s - tLow - tq * tBand);
			tLow += tf * tBand;
			s = tLow;
			if ( i < clickLen && click > 0f )
			{
				noise ^= noise << 13; noise ^= noise >> 17; noise ^= noise << 5;
				float env = 1f - i / (float)clickLen;
				clickLp += clickK * ((noise & 0xFFFF) / 32768f - 1f - clickLp);
				s += clickLp * click * env * env;
			}

			if ( bf > 0f )
			{
				float high = s - bLow - BodyDamp * bBand;
				bBand += bf * high;
				bLow += bf * bBand;
				s = high + BodyPeak * bBand;
			}
			if ( driven )
			{
				s = MathF.Tanh( s * drive ) * driveNorm;
				cBand += cf * (s - cLow - CabDamp * cBand);
				cLow += cf * cBand;
				s = cLow;
			}
			float dc = s - dcX + dcR * dcY;
			dcX = s; dcY = dc;

			int idx = start + i;
			if ( idx >= clipFrom )
			{
				float v = dc * amp;
				bufL[idx] += v * gL;
				bufR[idx] += v * gR;
			}
		}
	}

	const float CabHz = 3200f, CabDamp = 1.1f;
	const float ClickHz = 2500f;
	const float BodyDamp = 0.35f, BodyPeak = 0.6f;

	// Raised-cosine step over `edge` samples: 0 before, 1 after.
	static float Step( int i, int edge )
	{
		if ( i <= 0 ) return 0f;
		if ( i >= edge ) return 1f;
		return 0.5f - 0.5f * MathF.Cos( MathF.PI * i / edge );
	}

	// Loop gain g and one-pole coefficient a so the fundamental rings t60 seconds and a partial at
	// 1 kHz rings t60k: per pass the loop must lose 60 dB / (f0 · T60) at each frequency.
	static void LoopFilter( float f0, float t60, float t60k, int sr, out float g, out float a )
	{
		g = (float)Math.Pow( 10, -3.0 / (f0 * Math.Max( 0.01f, t60 )) );
		double r = Math.Pow( 10, -3.0 / f0 * (1.0 / Math.Max( 0.005f, t60k ) - 1.0 / Math.Max( 0.01f, t60 )) );
		r = Math.Clamp( r, 1e-4, 0.999999 );
		double c = Math.Cos( 2 * Math.PI * Math.Min( 1000.0, sr * 0.45 ) / sr );
		double r2 = r * r, p = 1 - r2 * c, q = 1 - r2;
		a = (float)((p - Math.Sqrt( Math.Max( 0, p * p - q * q ) )) / q);
	}

	// The one-pole's delay at the fundamental, taken off the line so the loop stays in tune.
	static float PhaseDelay( float a, float f0, int sr )
	{
		double w = 2 * Math.PI * f0 / sr;
		return (float)(Math.Atan2( a * Math.Sin( w ), 1 - a * Math.Cos( w ) ) / w);
	}
}
