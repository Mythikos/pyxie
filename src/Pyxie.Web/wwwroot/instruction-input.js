// Blazorise sends the entire CodeMirror value on each edit. Reject oversized pastes in the editor
// before they reach SignalR, keeping the previous draft and the circuit available.
customElements.define("pyx-instruction-input", class extends HTMLElement {
	connectedCallback() {
		this.observe = new MutationObserver(() => this.bindEditor());
		this.observe.observe(this, { childList: true, subtree: true });
		this.bindEditor();
	}

	bindEditor() {
		const editor = this.querySelector(".CodeMirror")?.CodeMirror;
		const error = this.querySelector("[data-length-error]");
		if (!editor || !error) return;

		const limit = Number(this.dataset.limit);
		this.editor = editor;
		this.checkLength = (document, change) => {
			const last = { line: document.lastLine(), ch: Infinity };
			const retained = document.indexFromPos(last) - (document.indexFromPos(change.to) - document.indexFromPos(change.from));
			const inserted = change.text.reduce((length, line) => length + line.length, change.text.length - 1);
			error.hidden = retained + inserted <= limit;
			if (!error.hidden) change.cancel();
		};
		editor.on("beforeChange", this.checkLength);
		this.observe.disconnect();
	}

	disconnectedCallback() {
		this.observe.disconnect();
		this.editor?.off("beforeChange", this.checkLength);
	}
});
