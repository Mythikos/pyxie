namespace Pyxie.Web.Components.Controls;

/// <summary>What a button or an alert is for, which sets how it is drawn.</summary>
public enum Color
{
	/// <summary>An ordinary action, drawn in the control border.</summary>
	Default,

	/// <summary>The main action, drawn in the primary green.</summary>
	Primary,

	/// <summary>An action that deletes, or an error.</summary>
	Danger,

	/// <summary>A warning.</summary>
	Warning,

	/// <summary>An action drawn in the color of the coat.</summary>
	Dark,
}
