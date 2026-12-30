namespace Pyxie.Web.Components.Controls;

/// <summary>A switch that is on or off, and the text beside it.</summary>
public partial class Switch : ValueControlBase<bool>
{
	private readonly string _id = ControlId.Next();

	private string SwitchId => ElementId ?? _id;
}
