// The browser side of the controls in Components/Controls: what has to happen on the key press or the click itself, before the server could answer.

const visible = element => element.getClientRects().length > 0;

// A dialog. The server shows and hides it through data-open; Escape and a press on the backdrop only ask, with a modaldismiss event.
customElements.define("pyx-modal", class extends HTMLElement {
	static observedAttributes = ["data-open"];

	connectedCallback() {
		this.addEventListener("pointerdown", event => {
			// A press outside an open list only closes the list.
			this.pressedBackdrop = this.isBackdrop(event.target) && !this.querySelector("pyx-select [aria-expanded=true]");
		});
		this.addEventListener("click", event => {
			if (this.pressedBackdrop && this.isBackdrop(event.target)) this.dismiss(false);
		});
		this.onKey = event => this.handleKey(event);
		document.addEventListener("keydown", this.onKey);
	}

	disconnectedCallback() {
		document.removeEventListener("keydown", this.onKey);
	}

	attributeChangedCallback(name, before, after) {
		// The content of a dialog that opens for the first time is drawn in the same go, after this element.
		if (before === null && after !== null) requestAnimationFrame(() => {
			if (!this.isOpen || this.contains(document.activeElement)) return;

			const first = this.focusables(".ant-modal-body")[0] ?? this.focusables()[0];
			first?.focus();
			// The caret goes after the text; a long one still shows its start.
			if (first) first.scrollLeft = 0;
		});
	}

	get isOpen() {
		return this.hasAttribute("data-open");
	}

	isBackdrop(target) {
		return target.classList.contains("ant-modal-wrap");
	}

	focusables(within = "") {
		return [...this.querySelectorAll(`${within} :is(a[href], button, input, select, textarea, summary, [tabindex]):not(:disabled, [tabindex="-1"])`)].filter(visible);
	}

	dismiss(byEscape) {
		this.dispatchEvent(new CustomEvent("modaldismiss", { bubbles: true, detail: byEscape }));
	}

	handleKey(event) {
		if (!this.isOpen || event.defaultPrevented || event.isComposing) return;

		if (event.key === "Escape") {
			this.dismiss(true);
		} else if (event.key === "Tab") {
			const focusables = this.focusables();
			const edge = event.shiftKey ? focusables[0] : focusables.at(-1);
			if (document.activeElement !== edge && this.contains(document.activeElement)) return;

			event.preventDefault();
			(event.shiftKey ? focusables.at(-1) : focusables[0])?.focus();
		}
	}
});

// A select. The list opens and closes here, without asking the server, and choosing presses the item, which the server listens to. The focus stays on the combobox; aria-activedescendant follows the item the keyboard is on.
customElements.define("pyx-select", class extends HTMLElement {
	// Blazor adds the content after it has added this element, so nothing here looks for it before it is used.
	connectedCallback() {
		this.typed = "";
		this.onMove = () => this.place();
		this.addEventListener("mousedown", event => {
			event.preventDefault();
			if (this.input.disabled || this.list.contains(event.target)) return;
			this.input.focus();
			this.isOpen ? this.close() : this.open();
		});
		this.addEventListener("mousemove", event => {
			const item = event.target.closest("[role=option]");
			if (item) this.activate(item, false);
		});
		this.addEventListener("click", event => {
			if (event.target.closest("[role=option]")) this.close();
		});
		this.addEventListener("keydown", event => this.handleKey(event));
		this.addEventListener("focusout", () => this.close());
	}

	disconnectedCallback() {
		this.stopFollowing();
	}

	get box() {
		return this.querySelector(".ant-select");
	}

	get input() {
		return this.querySelector(".ant-select-input");
	}

	get list() {
		return this.querySelector(".ant-select-dropdown");
	}

	get isOpen() {
		return this.input.getAttribute("aria-expanded") === "true";
	}

	get items() {
		return [...this.list.querySelectorAll("[role=option]")];
	}

	open() {
		this.input.setAttribute("aria-expanded", "true");
		this.place();
		const chosen = this.items.find(item => item.getAttribute("aria-selected") === "true");
		if (chosen) this.activate(chosen);
		window.addEventListener("scroll", this.onMove, true);
		window.addEventListener("resize", this.onMove);
	}

	close() {
		this.input.setAttribute("aria-expanded", "false");
		this.activate(null);
		this.stopFollowing();
	}

	stopFollowing() {
		window.removeEventListener("scroll", this.onMove, true);
		window.removeEventListener("resize", this.onMove);
	}

	// Below the box, or above it when only there is room for it.
	place() {
		const box = this.box.getBoundingClientRect();
		const parent = (this.list.offsetParent ?? document.documentElement).getBoundingClientRect();
		const height = this.list.offsetHeight;
		const above = box.bottom + height > window.innerHeight && box.top - height >= 0;
		this.list.style.width = `${box.width}px`;
		this.list.style.left = `${box.left - parent.left}px`;
		this.list.style.top = `${(above ? box.top - height : box.bottom) - parent.top}px`;
	}

	activate(item, scroll = true) {
		if (this.active === item) return;

		this.active?.removeAttribute("data-active");
		this.active = item;
		if (item) {
			item.id ||= `${this.list.id}-${this.items.indexOf(item)}`;
			item.setAttribute("data-active", "");
			this.input.setAttribute("aria-activedescendant", item.id);
			if (scroll) item.scrollIntoView({ block: "nearest" });
		} else {
			this.input.removeAttribute("aria-activedescendant");
		}
	}

	handleKey(event) {
		const key = event.key;
		if (key === "Tab" || event.ctrlKey || event.metaKey) return;

		const letter = key.length === 1 && (key !== " " || this.typed !== "");
		const opens = ["ArrowDown", "ArrowUp", "Enter", " ", "Home", "End"].includes(key) || letter;
		if (!opens && !(this.isOpen && key === "Escape")) return;

		// What the select does with a key goes no further, so Escape closes the list and not the dialog it is in.
		event.preventDefault();
		event.stopPropagation();
		if (key === "Escape") return this.close();

		const wasOpen = this.isOpen;
		if (!wasOpen) this.open();

		const items = this.items;
		const at = items.indexOf(this.active);
		if (letter) this.find(key, items, at);
		else if (key === "Home") this.activate(items[0]);
		else if (key === "End") this.activate(items.at(-1));
		else if (!wasOpen) this.activate(this.active ?? items[0] ?? null);
		else if (key === "ArrowDown") this.activate(items[Math.min(at + 1, items.length - 1)]);
		else if (key === "ArrowUp" && !event.altKey) this.activate(items[Math.max(at - 1, 0)]);
		else this.active ? this.active.click() : this.close();
	}

	// Goes to the next item that starts with what was typed. The same letter again goes to the one after.
	find(letter, items, at) {
		clearTimeout(this.forget);
		this.forget = setTimeout(() => this.typed = "", 500);
		this.typed += letter.toLowerCase();
		const text = [...this.typed].every(each => each === this.typed[0]) ? this.typed[0] : this.typed;
		const from = text.length === 1 ? at + 1 : Math.max(at, 0);
		const found = [...items.slice(from), ...items.slice(0, from)].find(item => item.textContent.trim().toLowerCase().startsWith(text));
		if (found) this.activate(found);
	}
});

// A number field takes digits only, and the arrow keys press its arrows. The window sees both before Blazor does.
window.addEventListener("beforeinput", event => {
	if (event.target.classList?.contains("ant-input-number-input") && event.data && !/\d/.test(event.data)) event.preventDefault();
}, true);
window.addEventListener("input", event => {
	const field = event.target;
	if (!field.classList?.contains("ant-input-number-input") || !/\D/.test(field.value)) return;

	const caret = field.value.slice(0, field.selectionStart).replace(/\D/g, "").length;
	field.value = field.value.replace(/\D/g, "");
	field.setSelectionRange(caret, caret);
}, true);
window.addEventListener("keydown", event => {
	const step = { ArrowUp: "up", ArrowDown: "down" }[event.key];
	if (!step || !event.target.classList?.contains("ant-input-number-input")) return;

	event.preventDefault();
	event.target.parentElement.querySelector(`[data-step=${step}]`).click();
}, true);

// The ring that spreads from a control when it is pressed.
document.addEventListener("click", event => {
	const pressed = event.target.closest?.(".ant-btn, .ant-switch");
	if (!pressed || matchMedia("(prefers-reduced-motion: reduce)").matches) return;

	const style = getComputedStyle(pressed);
	const color = pressed.matches(".ant-btn-variant-outlined") ? style.borderTopColor : style.backgroundColor;
	pressed.animate([{ boxShadow: `0 0 0 0 color-mix(in srgb, ${color} 20%, transparent)` }, { boxShadow: `0 0 0 6px color-mix(in srgb, ${color} 0%, transparent)` }], { duration: 400, easing: "cubic-bezier(0.08, 0.82, 0.17, 1)" });
});

Blazor.registerCustomEventType("modaldismiss", { createEventArgs: event => ({ byEscape: event.detail }) });
