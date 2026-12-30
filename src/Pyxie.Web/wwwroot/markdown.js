import "./lib/easymde/easymde.min.js";

// Sets up the editor on a textarea. The receiver is the Markdown component, which gets every edit and renders the preview.
export function create(textarea, receiver, { value, status, maxHeight }) {
	// The editor lights a button up by its name, while the caret is in text of that kind.
	const button = (action, name, text, title) => ({ name, action, className: `markdown-${name}`, text, title });
	const editor = new EasyMDE({
		element: textarea,
		initialValue: value,
		status,
		maxHeight,
		spellChecker: false,
		autoDownloadFontAwesome: false,
		sideBySideFullscreen: false,
		toolbar: [button(EasyMDE.toggleBold, "bold", "B", "Bold"), button(EasyMDE.toggleItalic, "italic", "I", "Italic"), button(EasyMDE.toggleHeadingSmaller, "heading", "H", "Heading"), button(EasyMDE.toggleCodeBlock, "code", "</>", "Code block")],
		previewRender: (text, preview) => {
			receiver.invokeMethodAsync("RenderPreviewAsync", text).then(html => preview.innerHTML = html);
			return preview.innerHTML;
		},
	});
	const label = textarea.getAttribute("aria-label");
	if (label) editor.codemirror.getInputField().setAttribute("aria-label", label);

	let setting = false;
	editor.codemirror.on("change", () => {
		if (!setting) receiver.invokeMethodAsync("EditedAsync", editor.value());
	});

	return {
		setValue(text) {
			setting = true;
			editor.value(text);
			setting = false;
		},
		dispose() {
			editor.cleanup();
		},
	};
}
