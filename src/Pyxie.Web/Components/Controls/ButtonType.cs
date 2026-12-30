namespace Pyxie.Web.Components.Controls;

/// <summary>What pressing a button does in the browser.</summary>
public enum ButtonType
{
	/// <summary>Raises <see cref="Button.Clicked"/> only.</summary>
	Button,

	/// <summary>Submits the form the button is in.</summary>
	Submit,

	/// <summary>Follows <see cref="Button.To"/>, as a link drawn as a button.</summary>
	Link,
}
