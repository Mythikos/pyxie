using Microsoft.AspNetCore.Components;

namespace Pyxie.Web.Components.Controls;

/// <summary>Declares the events of Pyxie's own elements, which <c>controls.js</c> registers in the browser.</summary>
[EventHandler("onmodaldismiss", typeof(ModalDismissEventArgs), enableStopPropagation: true, enablePreventDefault: false)]
public static class EventHandlers
{
}
