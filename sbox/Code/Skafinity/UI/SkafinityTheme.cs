using Sandbox;

namespace Skafinity;

/// <summary>
/// Runtime palette for <see cref="SkafinityMusicPanel"/>. The whole palette derives from one
/// hue, so a consuming game retints the board by setting a single colour:
/// <code>SkafinityTheme.Accent = Color.Parse( myAccentHex );</code>
/// Leave it unset and the board is neutral gray-on-black, which is what a drop-in library
/// should look like — colour is the consumer's call, not this library's.
/// </summary>
/// <remarks>
/// A runtime value rather than a stylesheet token because a consuming game vendors this library
/// and must not patch it, so a compile-time colour could never be the game's. The board reads
/// these every frame it draws, so a change shows on the next frame.
///
/// <c>web/palette.js</c> is a port of this derivation, and <c>test/palette.mjs</c> reads the
/// factors and alphas out of this file to hold the two together: keep the
/// <c>Name =&gt; Rgb( Scale( Hue, 0.09f ) )</c> and <c>Name =&gt; White( 0.12f )</c> shapes.
/// </remarks>
public static class SkafinityTheme
{
	// Unset = neutral. A mid gray rather than a dark one: the palette below scales DOWN for the
	// fills and UP toward white for the text, so the hue it starts from has to sit between them
	// for both ends to land — a near-black accent gives invisible fills.
	static readonly Color NeutralAccent = Color.Parse( "#7a7a7a" ) ?? Color.White;

	/// <summary>The hue the whole palette derives from. Null (the default) = neutral gray/black.
	/// Set it once at startup, or whenever your game's own theme changes.</summary>
	public static Color? Accent { get; set; }

	static Color Hue => Accent ?? NeutralAccent;

	// The factors are WallTheme's (rotaliate), so a game that passes its wall accent in gets the
	// board it already has elsewhere.
	/// <summary>Board background (near-black tint of the accent).</summary>
	public static Color Bg => Rgb( Scale( Hue, 0.09f ) );
	/// <summary>Button / cell / box fill — deeper than the board.</summary>
	public static Color Cell => Rgb( Scale( Hue, 0.04f ) );
	/// <summary>A filled cell.</summary>
	public static Color CellFill => Rgb( Scale( Hue, 0.6f ) );
	/// <summary>A wash of <see cref="CellFill"/> — a cached playlist row.</summary>
	public static Color CellFillSoft => Rgba( Scale( Hue, 0.6f ), 0.25f );
	/// <summary>The accent itself: slider fills, progress bars, status lines.</summary>
	public static Color AccentColor => Rgb( Hue );
	/// <summary>Background of an active toggle / the current playlist row.</summary>
	public static Color AccentBg => Rgba( Hue, 0.2f );
	/// <summary>Primary text.</summary>
	public static Color Text => Rgba( Mix( Hue, 0.8f ), 0.9f );
	/// <summary>Labels and secondary lines.</summary>
	public static Color TextDim => Rgba( Mix( Hue, 0.72f ), 0.7f );

	// ── Neutral edges ──
	// White alphas rather than accent tints, so they read against any accent a host passes in.
	/// <summary>The board's own outline.</summary>
	public static Color Edge => White( 0.12f );
	/// <summary>Dividers and box outlines.</summary>
	public static Color Rule => White( 0.10f );
	/// <summary>A hovered control's border.</summary>
	public static Color Hover => White( 0.35f );
	/// <summary>A selected / current border.</summary>
	public static Color Pick => White( 0.85f );
	/// <summary>A playlist row that is rendered and waiting.</summary>
	public static Color Busy => White( 0.55f );
	/// <summary>Neutral inputs (the text boxes) and the progress bar's trough.</summary>
	public static Color Surface => White( 0.07f );
	/// <summary>A slider's trough.</summary>
	public static Color Trough => White( 0.18f );

	// Component-wise helpers (avoid relying on Color operators), matching the sibling repos' style.
	static Color Scale( Color c, float f ) => new Color( c.r * f, c.g * f, c.b * f );
	static Color Mix( Color c, float towardWhite ) => new Color(
		c.r + ( 1f - c.r ) * towardWhite,
		c.g + ( 1f - c.g ) * towardWhite,
		c.b + ( 1f - c.b ) * towardWhite );

	static Color Rgb( Color c ) => new Color( c.r, c.g, c.b, 1f );
	static Color Rgba( Color c, float a ) => new Color( c.r, c.g, c.b, a );
	static Color White( float a ) => new Color( 1f, 1f, 1f, a );
}
