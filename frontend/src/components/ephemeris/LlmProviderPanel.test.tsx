import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";

const { getLlmProviderMock, testLlmProviderMock, updateLlmProviderMock } = vi.hoisted(() => ({
	getLlmProviderMock: vi.fn(),
	testLlmProviderMock: vi.fn(),
	updateLlmProviderMock: vi.fn(),
}));

vi.mock("@backend/api", () => ({
	getLlmProvider: getLlmProviderMock,
	testLlmProvider: testLlmProviderMock,
	updateLlmProvider: updateLlmProviderMock,
}));

import { LlmProviderPanel } from "@components/ephemeris/LlmProviderPanel";

const disabledProvider = {
	provider: "disabled",
	model: "",
	endpoint: "",
	source: "default",
	available: false,
	detail: "Deterministic fallback mode.",
};

describe("LlmProviderPanel", () => {
	beforeEach(() => {
		getLlmProviderMock.mockReset();
		testLlmProviderMock.mockReset();
		updateLlmProviderMock.mockReset();
		getLlmProviderMock.mockResolvedValue(disabledProvider);
	});

	it("shows Ollama, Claude, and Codex as provider choices", async () => {
		render(<LlmProviderPanel />);

		const provider = await screen.findByLabelText("Provider");
		expect((provider as HTMLSelectElement).value).toBe("disabled");
		expect(screen.getByRole("option", { name: "Ollama" })).toBeTruthy();
		expect(screen.getByRole("option", { name: "Claude CLI" })).toBeTruthy();
		expect(screen.getByRole("option", { name: "Codex CLI" })).toBeTruthy();
	});

	it("saves Claude with the safe default model", async () => {
		const user = userEvent.setup();
		const onChanged = vi.fn();
		updateLlmProviderMock.mockResolvedValue({
			provider: "claude",
			model: "sonnet",
			endpoint: "",
			source: "saved",
			available: true,
			detail: "Claude CLI · sonnet",
		});
		render(<LlmProviderPanel onChanged={onChanged} />);

		await user.selectOptions(await screen.findByLabelText("Provider"), "claude");
		expect((screen.getByLabelText("Model") as HTMLInputElement).value).toBe("sonnet");
		await user.click(screen.getByRole("button", { name: "Save provider" }));

		await waitFor(() => expect(updateLlmProviderMock).toHaveBeenCalledWith({
			provider: "claude",
			model: "sonnet",
			endpoint: "",
		}));
		expect(onChanged).toHaveBeenCalledOnce();
		expect(screen.getByRole("status").textContent).toContain("Provider selection saved locally.");
	});

	it("saves pending edits before checking CLI authentication", async () => {
		const user = userEvent.setup();
		updateLlmProviderMock.mockResolvedValue({
			provider: "codex",
			model: "gpt-5.6-sol",
			endpoint: "",
			source: "saved",
			available: true,
			detail: "Codex CLI · gpt-5.6-sol",
		});
		testLlmProviderMock.mockResolvedValue({
			success: true,
			message: "Codex CLI is authenticated.",
		});
		render(<LlmProviderPanel />);

		await user.selectOptions(await screen.findByLabelText("Provider"), "codex");
		await user.click(screen.getByRole("button", { name: "Check connection" }));

		await waitFor(() => expect(testLlmProviderMock).toHaveBeenCalledOnce());
		expect(updateLlmProviderMock).toHaveBeenCalledBefore(testLlmProviderMock);
		expect(screen.getByRole("status").textContent).toContain("Codex CLI is authenticated.");
	});
});
