import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";

const { acceptProposalMock, runIntelligenceMock } = vi.hoisted(() => ({
	acceptProposalMock: vi.fn(),
	runIntelligenceMock: vi.fn(),
}));

vi.mock("@backend/api", () => ({
	acceptProposal: acceptProposalMock,
	runIntelligence: runIntelligenceMock,
}));

import { IntelligencePanel } from "@components/ephemeris/IntelligencePanel";

function renderPanel() {
	return render(
		<MemoryRouter>
			<IntelligencePanel projectId="project-1" projectName="Celestial" />
		</MemoryRouter>,
	);
}

describe("IntelligencePanel", () => {
	beforeEach(() => {
		acceptProposalMock.mockReset();
		runIntelligenceMock.mockReset();
	});

	it("offers prompt-free feature discovery inside Plan", async () => {
		runIntelligenceMock.mockResolvedValue({
			operation: "plan",
			projectId: "project-1",
			markdown: "## Candidate features",
			citations: {},
			run: {
				model: "test-model",
				usedFallback: false,
				inputTokens: 10,
				outputTokens: 10,
			},
			proposal: null,
		});
		const user = userEvent.setup();
		renderPanel();

		await user.click(screen.getByRole("button", { name: /ask ephemeris/i }));
		expect(screen.queryByRole("switch", { name: /suggest new features/i })).toBeNull();

		await user.click(screen.getByRole("button", { name: /^Plan\b/ }));
		const toggle = screen.getByRole("switch", { name: /suggest new features/i });
		await user.click(toggle);

		expect(toggle.getAttribute("aria-checked")).toBe("true");
		expect(screen.getByPlaceholderText(/optional feature constraints/i)).toBeTruthy();
		await user.click(screen.getByRole("button", { name: /suggest features/i }));

		await waitFor(() => expect(runIntelligenceMock).toHaveBeenCalledOnce());
		const [project, operation, instruction, createProposal, appendFeatureCandidates] =
			runIntelligenceMock.mock.calls[0];
		expect(project).toBe("project-1");
		expect(operation).toBe("plan");
		expect(createProposal).toBe(true);
		expect(appendFeatureCandidates).toBe(true);
		expect(instruction).toContain("Feature-discovery mode");
		expect(instruction).toContain("preserve it and append the new candidates deterministically");
		expect(instruction).toContain('"## Tasks — Feature candidates"');
	});

	it("appends optional constraints to the built-in feature instruction", async () => {
		runIntelligenceMock.mockResolvedValue({
			operation: "plan",
			projectId: "project-1",
			markdown: "Done",
			citations: {},
			run: { model: "test-model", usedFallback: false, inputTokens: 1, outputTokens: 1 },
			proposal: null,
		});
		const user = userEvent.setup();
		renderPanel();

		await user.click(screen.getByRole("button", { name: /ask ephemeris/i }));
		await user.click(screen.getByRole("button", { name: /^Plan\b/ }));
		await user.click(screen.getByRole("switch", { name: /suggest new features/i }));
		await user.type(screen.getByPlaceholderText(/optional feature constraints/i), "Prioritize accessibility.");
		await user.click(screen.getByRole("button", { name: /suggest features/i }));

		await waitFor(() => expect(runIntelligenceMock).toHaveBeenCalledOnce());
		expect(runIntelligenceMock.mock.calls[0][2]).toContain(
			"Additional user constraints:\nPrioritize accessibility.",
		);
	});

	it("automatically accepts an LLM feature proposal when Auto-add is enabled", async () => {
		const pendingProposal = {
			id: "proposal-1",
			status: "pending",
			beforeContent: "<!-- ephemeris:plan:start -->\n## Tasks\n- [ ] Existing task\n<!-- ephemeris:plan:end -->",
			afterContent: "<!-- ephemeris:plan:start -->\n## Tasks\n- [ ] Existing task\n- [ ] Accessible command palette\n<!-- ephemeris:plan:end -->",
		};
		const acceptedProposal = { ...pendingProposal, status: "accepted" };
		runIntelligenceMock.mockResolvedValue({
			operation: "plan",
			projectId: "project-1",
			markdown: "## Tasks\n\n- [ ] Accessible command palette",
			citations: {},
			run: { model: "test-model", usedFallback: false, inputTokens: 2, outputTokens: 3 },
			proposal: pendingProposal,
		});
		acceptProposalMock.mockResolvedValue({
			success: true,
			message: "Accepted.",
			proposal: acceptedProposal,
		});
		const user = userEvent.setup();
		renderPanel();

		await user.click(screen.getByRole("button", { name: /ask ephemeris/i }));
		await user.click(screen.getByRole("button", { name: /^Plan\b/ }));
		await user.click(screen.getByRole("switch", { name: /suggest new features/i }));
		await user.click(screen.getByRole("switch", { name: /automatically add features/i }));
		await user.click(screen.getByRole("button", { name: /suggest & add features/i }));

		await waitFor(() => expect(acceptProposalMock).toHaveBeenCalledWith("proposal-1"));
		expect(screen.getByText(/feature tasks were appended to the plan/i)).toBeTruthy();
		expect(screen.getByText("Added to board")).toBeTruthy();
		expect(screen.queryByText("Proposal ready")).toBeNull();
	});

	it("leaves a proposal pending when Auto-add would remove existing work", async () => {
		runIntelligenceMock.mockResolvedValue({
			operation: "plan",
			projectId: "project-1",
			markdown: "## Tasks\n\n- [ ] New feature",
			citations: {},
			run: { model: "test-model", usedFallback: false, inputTokens: 2, outputTokens: 3 },
			proposal: {
				id: "proposal-destructive",
				status: "pending",
				beforeContent: "<!-- ephemeris:plan:start -->\n## Milestone 1 — Existing\n- [ ] Keep this task\n<!-- ephemeris:plan:end -->",
				afterContent: "<!-- ephemeris:plan:start -->\n## Tasks\n- [ ] New feature\n<!-- ephemeris:plan:end -->",
			},
		});
		const user = userEvent.setup();
		renderPanel();

		await user.click(screen.getByRole("button", { name: /ask ephemeris/i }));
		await user.click(screen.getByRole("button", { name: /^Plan\b/ }));
		await user.click(screen.getByRole("switch", { name: /suggest new features/i }));
		await user.click(screen.getByRole("switch", { name: /automatically add features/i }));
		await user.click(screen.getByRole("button", { name: /suggest & add features/i }));

		expect(await screen.findByText(/omitted existing work/i)).toBeTruthy();
		expect(screen.getByText(/Milestone 1 — Existing/)).toBeTruthy();
		expect(acceptProposalMock).not.toHaveBeenCalled();
		expect(screen.getByText("Proposal ready")).toBeTruthy();
	});

	it("never auto-applies deterministic fallback output", async () => {
		runIntelligenceMock.mockResolvedValue({
			operation: "plan",
			projectId: "project-1",
			markdown: "Fallback plan",
			citations: {},
			run: { model: "fallback", usedFallback: true, inputTokens: 1, outputTokens: 1 },
			proposal: { id: "proposal-fallback", status: "pending" },
		});
		const user = userEvent.setup();
		renderPanel();

		await user.click(screen.getByRole("button", { name: /ask ephemeris/i }));
		await user.click(screen.getByRole("button", { name: /^Plan\b/ }));
		await user.click(screen.getByRole("switch", { name: /suggest new features/i }));
		await user.click(screen.getByRole("switch", { name: /automatically add features/i }));
		await user.click(screen.getByRole("button", { name: /suggest & add features/i }));

		expect(await screen.findByText(/used the deterministic fallback/i)).toBeTruthy();
		expect(acceptProposalMock).not.toHaveBeenCalled();
		expect(screen.getByText("Proposal ready")).toBeTruthy();
	});
});
