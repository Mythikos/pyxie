namespace Pyxie.Web.Components.Controls;

/// <summary>A label, the field it names, and the field's error, one below the other.</summary>
public partial class Field : ControlBase
{
	/// <summary>Gets the id the label points at and the field takes when it has none of its own.</summary>
	public string ControlId { get; } = Controls.ControlId.Next();
}
