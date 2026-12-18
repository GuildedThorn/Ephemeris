import { describe, expect, it, vi } from "vitest";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { PulseRecommendation } from "@backend/types";
import { PulseRecommendationCard } from "@components/ephemeris/PulseRecommendationCard";

const recommendation: PulseRecommendation = {
	id: "rec-1",
	rank: 1,
	projectId: "project-1",
	projectSlug: "ephemeris",
	projectName: "Ephemeris",
	workItemId: "task-1",
	workItemKind: "task",
	title: "Close the Pulse loop",
	objective: "Ship one evidence-backed execution session.",
	score: 87,
	estimateMinutes: 60,
	confidence: 82,
	whyNow: "It unblocks the daily workflow and fits tonight's window.",
	firstStep: "Run the current integration baseline.",
	definitionOfDone: "The execution loop is verified and indexed.",
	breakdown: {
		leverage: 22,
		urgency: 8,
		readiness: 15,
		timeFit: 15,
		energyFit: 10,
		momentum: 10,
		evidenceConfidence: 8,
		penalty: 1,
		total: 87,
	},
	reasons: ["High project priority (P4).", "Fits the 60-minute window."],
	warnings: ["Effort is inferred."],
	citations: [{ key: "W1", label: "Close the Pulse loop", sourceUri: "ephemeris://work-items/task-1" }],
};

describe("PulseRecommendationCard", () => {
	it("shows the recommendation score, rationale, evidence, and launch action", async () => {
		const launch = vi.fn();
		render(<PulseRecommendationCard recommendation={recommendation} starting={false} onStart={launch} />);

		expect(screen.getByText("87")).toBeTruthy();
		expect(screen.getByText(/unblocks the daily workflow/i)).toBeTruthy();
		expect(screen.getByText(/high project priority/i)).toBeTruthy();
		expect(screen.getByText("W1")).toBeTruthy();

		await userEvent.setup().click(screen.getByRole("button", { name: /launch mission/i }));
		expect(launch).toHaveBeenCalledOnce();
	});

	it("keeps non-primary reasoning collapsed until requested", async () => {
		render(<PulseRecommendationCard recommendation={{ ...recommendation, rank: 2 }} starting={false} onStart={() => undefined} />);
		expect(screen.queryByText(/high project priority/i)).toBeNull();

		await userEvent.setup().click(screen.getByRole("button", { name: /inspect reasoning/i }));
		expect(screen.getByText(/high project priority/i)).toBeTruthy();
	});
});
