using System;

using static Skafinity.Osc;

namespace Skafinity;

// The rhythm guitar's amp and cabinet, and the note render that runs a string through them.
//
// Part of the MusicGen engine — see MusicGen.cs.

/// <summary>One guitar rig, string to speaker. The values per genre live beside the voice
/// (<c>RhythmGtrRig</c> in Voices/Guitar.cs); this is only their shape. Every frequency is in Hz
/// and every gain in dB unless named otherwise.</summary>
readonly struct GuitarRig
{
	// ── the string and the pick ──
	public float PickPos { get; init; }     // fraction of the string from the bridge
	public float PickHz { get; init; }      // pluck brightness, open strings
	public float RingT60 { get; init; }     // fundamental ring time of an open string, seconds
	public float RingDampHz { get; init; }  // loop low-pass of an open string
	public float MuteT60 { get; init; }     // the same two under a palm
	public float MuteDampHz { get; init; }
	public float MutePickHz { get; init; }
	// ── the pickup ──
	public float PickupPos { get; init; }
	public float PickupHz { get; init; }    // coil-and-cable resonance
	public float PickupQ { get; init; }
	// ── the preamp: a shelf that sets what the clipping bites on, two gain stages, a tone stack ──
	public float Gain { get; init; }        // linear gain per Drive²: the Drive knob is the amp's gain
	public float TightHz { get; init; }     // low shelf before the clipper: how tight the low end stays
	public float TightDb { get; init; }
	public float Bias { get; init; }        // stage asymmetry: even harmonics
	public float MidHz { get; init; }
	public float MidDb { get; init; }
	// ── the cabinet and the mic ──
	public float CabLowHz { get; init; }    // the closed box's low roll-off
	public float ThumpDb { get; init; }     // its resonance just above that roll-off
	public float DipHz { get; init; }       // the cone's break-up: a dip, then the presence peak
	public float DipDb { get; init; }
	public float PresenceHz { get; init; }
	public float PresenceDb { get; init; }
	public float CabHighHz { get; init; }   // the speaker's top end: fourth-order above this
	public float Level { get; init; }       // output trim, measured against the kit (`--levels`)
}

/// <summary>
/// The amp and the cab. Two soft-clipping gain stages with a low shelf in front of them, a mid
/// band and a treble shelf after, and the cabinet as a fixed set of filters — a box resonance, a
/// break-up dip and presence peak, and a steep top. A guitar speaker carries almost nothing above
/// 6 kHz; everything a distorted guitar sounds like happens under that wall.
///
/// The clipper is anti-aliased to first order (ADAA): each stage outputs the slope of its curve's
/// antiderivative across one sample instead of the curve itself, which suppresses the aliased
/// harmonics a driven stage generates far above Nyquist without oversampling.
/// </summary>
struct GuitarAmp
{
	BiquadF _tight, _inter, _dc, _mid, _treble, _cabLow, _thump, _dip, _presence, _top1, _top2;
	readonly float _g1, _g2, _bias, _off;
	double _u1, _f1, _u2, _f2;

	/// <param name="drive">The rhythm tone's drive (the DISTORTION knob is folded into it).</param>
	/// <param name="trebleDb">The TONE knob, as a treble shelf.</param>
	public GuitarAmp( in GuitarRig r, float drive, float trebleDb, int sr )
	{
		float gain = r.Gain * drive * drive;
		_g1 = MathF.Sqrt( gain );
		_g2 = MathF.Sqrt( gain );
		_bias = r.Bias;
		_off = Curve( r.Bias );
		_u1 = _u2 = r.Bias; _f1 = _f2 = Math.Sqrt( 1 + r.Bias * r.Bias );
		_tight = BiquadF.Shelf( r.TightHz, r.TightDb, false, sr );
		_inter = BiquadF.LowPass( 6500f, 0.6f, sr );
		_dc = BiquadF.HighPass( 30f, 0.6f, sr );
		_mid = BiquadF.Peak( r.MidHz, 0.8f, r.MidDb, sr );
		_treble = BiquadF.Shelf( 2500f, trebleDb, true, sr );
		_cabLow = BiquadF.HighPass( r.CabLowHz, 0.7f, sr );
		_thump = BiquadF.Peak( r.CabLowHz * 1.4f, 1.4f, r.ThumpDb, sr );
		_dip = BiquadF.Peak( r.DipHz, 1.2f, r.DipDb, sr );
		_presence = BiquadF.Peak( r.PresenceHz, 1.1f, r.PresenceDb, sr );
		_top1 = BiquadF.LowPass( r.CabHighHz, 0.9f, sr );
		_top2 = BiquadF.LowPass( r.CabHighHz * 1.2f, 0.6f, sr );
	}

	// The stage's curve is x/√(1+x²): tanh's shape with a softer knee, and an antiderivative,
	// √(1+x²), that costs one square root. Anti-aliased as (F(u) − F(u₋₁)) / (u − u₋₁), falling
	// back to the curve at the midpoint where that difference would cancel.
	static float Curve( double u ) => (float)(u / Math.Sqrt( 1 + u * u ));

	static float Clip( double u, ref double prev, ref double fPrev )
	{
		double f = Math.Sqrt( 1 + u * u ), du = u - prev;
		float y = Math.Abs( du ) > 1e-5 ? (float)((f - fPrev) / du ) : Curve( 0.5 * (u + prev) );
		prev = u; fPrev = f;
		return y;
	}

	public float Next( float x )
	{
		x = _tight.Next( x );
		x = Clip( x * _g1 + _bias, ref _u1, ref _f1 ) - _off;
		x = _dc.Next( _inter.Next( x ) );
		x = Clip( x * _g2 + _bias, ref _u2, ref _f2 ) - _off;
		x = _treble.Next( _mid.Next( x ) );
		x = _thump.Next( _cabLow.Next( x ) );
		x = _presence.Next( _dip.Next( x ) );
		return _top2.Next( _top1.Next( x ) );
	}
}

static class GuitarSynth
{
	/// <summary>The fretting hand lifting off: the string is choked over this long at the end of
	/// the note rather than cut.</summary>
	const float ChokeSeconds = 0.012f;

	const float ToneCentre = 2600f, TreblePerOctave = 3.5f;

	/// <summary>
	/// One guitar note: string → pickup → amp → cab, into <paramref name="l"/>/<paramref name="r"/>.
	/// A pure function of the event: it computes from the note's own start and writes only inside
	/// <c>[clipFrom, clipTo)</c>, so disjoint windows can render one note concurrently.
	///
	/// The event's Patch is read as a guitar, not as a synth: <c>Sustained</c> is an open string
	/// (false is palm-muted), <c>Breath</c> is how hard it is picked (0..1), <c>Drive</c> the amp's
	/// gain, <c>Cutoff</c> the TONE knob, and <c>PhaseSeed</c> decorrelates a double-tracked take.
	/// </summary>
	public static void Render( float[] l, float[] r, in NoteEvent ev, in GuitarRig rig, int sr,
		int clipFrom, int clipTo )
	{
		var p = ev.P;
		if ( p.Amp <= 0f ) return;
		bool open = p.Sustained;
		float hard = Math.Clamp( p.Breath, 0f, 1f );
		float pickHz = (open ? rig.PickHz : rig.MutePickHz) * (0.6f + 0.8f * hard);
		uint seed = unchecked( (uint)ev.Start * 2654435761u ^ (uint)(ev.Freq * 64f) * 40503u
			^ (uint)(p.PhaseSeed * 16777216f) );
		var str = new GuitarString( ev.Freq, sr,
			open ? rig.RingT60 : rig.MuteT60, open ? rig.RingDampHz : rig.MuteDampHz,
			rig.PickPos, rig.PickupPos, pickHz, rig.PickupHz, rig.PickupQ, seed );
		// The knob's 500 Hz..8 kHz range spans about four octaves around the house 2.6 kHz; an amp's
		// treble control moves its shelf by roughly ±8 dB end to end.
		float treble = Math.Clamp( TreblePerOctave * MathF.Log2( Math.Max( 1f, p.Cutoff ) / ToneCentre ), -8f, 8f );
		var amp = new GuitarAmp( rig, p.Drive, treble, sr );
		StereoGains( p.Pan, out float gL, out float gR );
		float level = p.Amp * rig.Level;

		int dur = ev.Dur, start = ev.Start;
		int end = Math.Min( Math.Min( l.Length, start + dur ), clipTo );
		int choke = Math.Max( 1, Math.Min( dur / 2, (int)(ChokeSeconds * sr) ) );
		int chokeAt = dur - choke;
		float follow = 0f;
		for ( int i = 0; start + i < end; i++ )
		{
			float y = amp.Next( str.Next( i ) );
			if ( i >= chokeAt ) y *= (float)(dur - i) / choke;
			// A muted note is over long before its slot is: stop once the pickup has gone quiet.
			follow = Math.Max( MathF.Abs( y ), follow * 0.9995f );
			if ( follow < 2e-5f && i > sr / 50 ) break;
			int idx = start + i;
			if ( idx >= clipFrom )
			{
				float v = y * level;
				l[idx] += v * gL;
				r[idx] += v * gR;
			}
		}
	}
}
