// Forgets the file picked before, so the same one can be picked again, and opens the picker. A browser refuses, with an error, when it no longer counts this as the person's own press.
export function showPicker(input) {
	input.value = "";
	input.showPicker();
}
