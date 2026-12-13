using System;

namespace Skafinity;

// The organ lead — a tonewheel organ through a rotary speaker.
//
// Part of the MusicGen engine — see MusicGen.cs.

static class LeadOrgan
{
	/// <summary>Drawbar pitches as multiples of the played note: 16′, 5⅓′, 8′, 4′, 2⅔′, 2′, 1⅗′, 1⅓′, 1′.</summary>
	static readonly double[] Ratio = { 0.5, 1.5, 1, 2, 3, 4, 5, 6, 8 };

	/// <summary>The registration, 0–8 per drawbar, each step 3 dB. 88 8600 000 is the full,
	/// round lead sound of a ska or rocksteady organ solo: the sub, the quint and the unison all
	/// out, the octave under them.</summary>
	static readonly int[] Drawbars = { 8, 8, 8, 6, 0, 0, 0, 0, 0 };

	/// <summary>Percussion: the 2⅔′ harmonic struck at each key-down and decaying fast, which is
	/// what gives an organ line its consonant-like front.</summary>
	const double PercLevel = 0.5, PercTau = 0.2;

	/// <summary>Key click: the contact bounce of nine busbars closing, a few ms of broadband noise.</summary>
	const double ClickLevel = 0.12, ClickTau = 0.0015;

	/// <summary>The rotary speaker on its fast speed. The rotor's angle is a function of absolute
	/// time, so consecutive notes hear one continuously spinning horn. Depths are the treble horn's
	/// (amplitude, and pitch from the Doppler shift); the bass drum, which carries the 16′, turns
	/// slower and only modulates amplitude.</summary>
	const double HornHz = 6.7, DrumHz = 5.8, HornAm = 0.22, HornFm = 0.0012, DrumAm = 0.12;

	public const float ReleaseSec = 0.012f;
	const float AttackSec = 0.004f;

	/// <summary>How hard the organ drives its preamp. The output is normalised after the clipper,
	/// so this is colour, not loudness; <see cref="OutLevel"/> is the loudness.</summary>
	const float Level = 0.45f;
	const float OutLevel = 1.274f;

	/// <summary>A tonewheel note: one sine per drawbar, gated (an organ key has no decay), with
	/// percussion, key click and the rotary speaker; then the speaker's preamp, softly driven.</summary>
	public static void Render( in LeadNote n, ref LeadSynth.Out o, int sr )
	{
		int len = o.Length;
		int nb = Ratio.Length;
		var gain = new double[nb];
		var ph = new double[nb];
		for ( int b = 0; b < nb; b++ )
		{
			gain[b] = Drawbars[b] == 0 || n.Freq * Ratio[b] > 0.45 * sr ? 0 : Math.Pow( 10, (Drawbars[b] - 8) * 3 / 20.0 );
			// Tonewheels free-run: a key connects to a wheel already turning.
			ph[b] = ((n.Start * 0.6180339887 * (b + 1)) % 1.0) * 2 * Math.PI;
		}
		int atk = Math.Max( 1, (int)(AttackSec * sr) );
		double relStep = Math.Exp( -1.0 / (ReleaseSec * sr) );
		double percStep = Math.Exp( -1.0 / (PercTau * sr) ), clickStep = Math.Exp( -1.0 / (ClickTau * sr) );
		var clickLp = LeadBiquad.LowPass( 6000, 0.7, sr );
		uint seed = LeadSynth.Seed( n );
		double perc = PercLevel, click = ClickLevel, rel = 1, percPh = ph[4];
		double tAbs = n.Start / (double)sr;
		const double Drive = 1.3;
		double norm = 1 / Math.Tanh( Drive );

		for ( int i = 0; i < len; i++ )
		{
			double env = i < atk ? i / (double)atk : 1;
			if ( i >= n.Dur ) { rel *= relStep; env *= rel; if ( rel < 0.001 ) break; }
			double t = tAbs + i / (double)sr;
			double horn = Math.Sin( 2 * Math.PI * HornHz * t ), drum = Math.Sin( 2 * Math.PI * DrumHz * t + 1.3 );
			double pm = LeadSynth.PitchMul( n, i, sr ) * (1 + HornFm * Math.Cos( 2 * Math.PI * HornHz * t ));
			double w0 = 2 * Math.PI * n.Freq * pm / sr;

			double treble = 0;
			for ( int b = 1; b < nb; b++ )
			{
				if ( gain[b] == 0 ) continue;
				ph[b] += w0 * Ratio[b];
				treble += gain[b] * Math.Sin( ph[b] );
			}
			ph[0] += w0 * Ratio[0];
			double bass = gain[0] * Math.Sin( ph[0] );
			percPh += w0 * 3;
			treble += perc * Math.Sin( percPh );
			perc *= percStep;

			double s = bass * (1 - DrumAm + DrumAm * drum) + treble * (1 - HornAm + HornAm * horn);
			s = Math.Tanh( s * Level * Drive ) * norm * env;
			float c = (float)(clickLp.Run( LeadSynth.Noise( ref seed ) ) * click);
			click *= clickStep;
			o.Add( i, ((float)s + c) * OutLevel );
		}
	}
}
