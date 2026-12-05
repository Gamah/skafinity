using System;
using Sandbox;
using Sandbox.UI;

namespace Skafinity.Paint;

/// <summary>
/// A panel with no stylesheet that draws its content in <see cref="Paint"/>. The engine still lays it
/// out (flexbox, from <see cref="Panel.Style"/> set in code) and still hit-tests it; what it draws
/// contributes nothing to that layout, so a panel whose size should follow its content measures the
/// content in <see cref="Sync"/> and writes the size into its style.
/// </summary>
/// <remarks>
/// <para>Every size here is in <b>layout</b> pixels, the unit <see cref="Panel.Style"/> is written in.
/// The engine multiplies those by <see cref="Panel.ScaleToScreen"/> to get the device pixels it lays
/// out and the painter draws in (a <c>ScreenPanel</c>'s scale is the viewport height over 1080), so
/// <see cref="OnDraw"/> scales the painter once and <see cref="Paint"/> works in layout pixels.</para>
///
/// <para><b>Text does not follow that scale</b> [SOURCE: rotaliate-sbox docs/painting.md, read
/// 2026-12-05]: the engine lays a text block out at the font size times the panel's scale inside the
/// rect it is handed, and a rect shorter than one line box renders nothing. So text goes through
/// <see cref="DrawText"/>, which hands the painter the rect in its own device pixels.</para>
///
/// <para>The engine decides a panel draws by walking its type's bases for an <c>OnDraw</c> override,
/// so declaring it here covers every subclass.</para>
/// </remarks>
public abstract class PaintPanel : Panel
{
	/// <summary>What the tooltip says while the pointer rests here; null for none.</summary>
	public Func<string> Tip { get; set; }

	/// <summary>The panel under the pointer that has a <see cref="Tip"/>, and how long it has been.
	/// Read by <see cref="PaintOverlay"/>, which draws the tooltip above everything else.</summary>
	internal static PaintPanel Hovered;
	internal static RealTimeSince HoveredSince;

	protected PaintPanel()
	{
		// Positioned, so an absolutely positioned child is laid out against this panel rather than
		// handed up to the nearest positioned ancestor (the CSS containing-block rule, which the
		// engine's flex layout follows). Without offsets it is otherwise identical to static.
		Style.Position = PositionMode.Relative;
	}

	/// <summary>Layout pixels per device pixel's inverse: what <see cref="Panel.Box"/> and
	/// <see cref="Panel.MousePosition"/> (device pixels) are divided by to land in layout pixels.</summary>
	protected float Scale => ScaleToScreen > 0f ? ScaleToScreen : 1f;

	/// <summary>The pointer, in this panel's layout pixels from its top-left.</summary>
	protected Vector2 LocalMouse => MousePosition / Scale;

	/// <summary>This panel's laid-out width in layout pixels; 0 before its first layout.</summary>
	protected float LayoutWidth => Box.Rect.Width / Scale;

	/// <summary>Called every frame by the board, visible or not: measure content, follow state,
	/// write the resulting size into <see cref="Panel.Style"/>. Must not depend on being drawn.</summary>
	public virtual void Sync() { }

	public sealed override void OnDraw( Painter painter )
	{
		var scale = Scale;
		if ( scale == 1f )
		{
			Paint( painter, painter.Bounds );
			return;
		}

		using var _ = painter.Scope();
		painter.Scale( scale );
		Paint( painter, new Rect( 0f, 0f, painter.Bounds.Width / scale, painter.Bounds.Height / scale ) );
	}

	/// <summary>Draw this panel. <paramref name="bounds"/> is its own rect in layout pixels.</summary>
	protected abstract void Paint( Painter painter, Rect bounds );

	/// <summary>Draw text into a layout-pixel rect. See the class remarks for why this is not
	/// <c>painter.Text</c>.</summary>
	protected void DrawText( Painter painter, Rect rect, string text, TextStyle style )
	{
		if ( string.IsNullOrEmpty( text ) )
			return;

		var scale = Scale;
		if ( scale == 1f )
		{
			painter.TextStyle = style;
			painter.Text( text, rect );
			return;
		}

		using var _ = painter.Scope();
		painter.Scale( 1f / scale );
		painter.TextStyle = style;
		painter.Text( text, new Rect( rect.Left * scale, rect.Top * scale, rect.Width * scale, rect.Height * scale ) );
	}

	protected override void OnMouseOver( MousePanelEvent e )
	{
		base.OnMouseOver( e );
		if ( Tip == null ) return;
		Hovered = this;
		HoveredSince = 0;
	}

	protected override void OnMouseOut( MousePanelEvent e )
	{
		base.OnMouseOut( e );
		if ( Hovered == this ) Hovered = null;
	}

	public override void OnDeleted()
	{
		base.OnDeleted();
		if ( Hovered == this ) Hovered = null;
	}

	/// <summary>Run <see cref="Sync"/> on every painted panel under <paramref name="root"/>.</summary>
	public static void SyncTree( Panel root )
	{
		if ( root is PaintPanel p ) p.Sync();
		foreach ( var child in root.Children )
			SyncTree( child );
	}

	internal static bool Inside( Rect r, Vector2 p ) =>
		p.x >= r.Left && p.x < r.Right && p.y >= r.Top && p.y < r.Bottom;
}

/// <summary>The board's type and shapes, in layout pixels.</summary>
public static class Look
{
	/// <summary>A request: the engine falls back to another family when this one is missing, which is
	/// why every label measures its own text rather than assuming an advance.</summary>
	public const string Font = "Consolas";

	public const float Radius = 2f;

	public const float FsTitle = 20f;
	/// <summary>Buttons, labels, the seed box.</summary>
	public const float FsBody = 12f;
	/// <summary>Times, playlist rows, the jump line.</summary>
	public const float FsSmall = 11f;
	/// <summary>Section headings, the playlist's genre and status.</summary>
	public const float FsTiny = 10f;
	/// <summary>Column headers, knob names and values.</summary>
	public const float FsMicro = 9f;

	public static TextStyle Style( float size, Color color, TextFlag align = TextFlag.LeftCenter, bool bold = false, float spacing = 0f )
	{
		var s = TextStyle.Default
			.WithFont( Font, size, bold ? 700 : 400 )
			.WithColor( color )
			.WithAlignment( align );
		return spacing > 0f ? s.WithLetterSpacing( spacing ) : s;
	}

	/// <summary>The box <paramref name="text"/> needs, in layout pixels, rounded up: a rect even a
	/// fraction narrower than the text ellipsises it, and one shorter than a line box draws nothing.</summary>
	public static Vector2 Measure( string text, float size, bool bold = false, float spacing = 0f )
	{
		var probe = string.IsNullOrEmpty( text ) ? " " : text;
		var scope = new TextRendering.Scope( probe, Color.White, size, Font, bold ? 700 : 400 )
		{
			LetterSpacing = spacing,
		};
		var m = scope.Measure();
		return new Vector2( string.IsNullOrEmpty( text ) ? 0f : MathF.Ceiling( m.x ) + 1f, MathF.Ceiling( MathF.Max( m.y, size ) ) );
	}

	/// <summary>A filled, optionally bordered rounded rect, the border drawn inside the rect.</summary>
	public static void Box( Painter painter, Rect r, Color fill, Color border, float borderWidth, float radius = Radius )
	{
		painter.Fill = fill;
		if ( borderWidth > 0f && border.a > 0f )
		{
			painter.Stroke = Stroke.Solid( border, borderWidth );
			var h = borderWidth * 0.5f;
			painter.Rect( new Rect( r.Left + h, r.Top + h, r.Width - borderWidth, r.Height - borderWidth ), radius );
		}
		else
		{
			painter.Stroke = Stroke.None;
			painter.Rect( r, radius );
		}
		painter.Stroke = Stroke.None;
	}
}
