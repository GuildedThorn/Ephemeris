import { startRegistration, startAuthentication } from "@simplewebauthn/browser";
import type {
	CreateProjectInput,
	CreateWorkItemInput,
	DashboardSnapshot,
	IntelligenceResult,
	LlmProviderDescriptor,
	LlmProviderHealth,
	LlmProviderName,
	ProjectGraph,
	ProjectRecord,
	ProjectSummary,
	ProposalRecord,
	ProposalReviewResult,
	ProposalStatus,
	ProjectEventRecord,
	PulseCompletionResult,
	PulseDashboardSnapshot,
	PulseEntryKind,
	PulseEntryRecord,
	PulseOutcome,
	PulsePlanInput,
	PulsePlanRecord,
	PulseSessionDetail,
	SystemStatus,
	WorkItemRecord,
} from "@backend/types";

async function asError(res: Response, fallback: string) {
	const text = await res.text().catch(() => "");
	if (!text) return new Error(fallback);
	try {
		const problem = JSON.parse(text) as { detail?: string; title?: string; message?: string };
		return new Error(problem.detail || problem.message || problem.title || fallback);
	} catch {
		return new Error(text || fallback);
	}
}

async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
	const headers = new Headers(init.headers);
	if (init.body && !headers.has("Content-Type")) headers.set("Content-Type", "application/json");
	const res = await fetch(path, { ...init, headers, credentials: "include" });
	if (!res.ok) throw await asError(res, `Request failed (${res.status}).`);
	if (res.status === 204) return undefined as T;
	return res.json() as Promise<T>;
}

/* ───────────────────────── Auth ───────────────────────── */

export async function register(username: string, password: string) {
	const res = await fetch("/api/auth/register", {
		method: "POST",
		headers: { "Content-Type": "application/json" },
		body: JSON.stringify({ username, password }),
		credentials: "include",
	});
	if (!res.ok) throw await asError(res, "Registration failed.");
	return res.json();
}

export async function logout() {
	const res = await fetch("/api/auth/logout", {
		method: "POST",
		credentials: "include",
		headers: { "Content-Type": "application/json" },
	});
	if (!res.ok) throw await asError(res, "Logout failed.");
	return res.json();
}

export async function updateUserData(userData: {
	FirstName?: string;
	LastName?: string;
	Email?: string;
}) {
	const res = await fetch("/api/user/updateData", {
		method: "POST",
		credentials: "include",
		headers: { "Content-Type": "application/json" },
		body: JSON.stringify(userData),
	});
	if (!res.ok) throw await asError(res, "Update failed.");
	return res.json();
}

/* ───────────────── WebAuthn (passkeys / security keys) ───────────────── */

export interface SecurityKey {
	id: string;
	nickname: string;
	createdAt: string;
	lastUsedAt: string;
}

export async function registerSecurityKey(nickname: string) {
	const begin = await fetch("/api/webauthn/register/begin", {
		method: "POST",
		credentials: "include",
	});
	if (!begin.ok) throw await asError(begin, "Couldn't start key registration.");
	const { id, optionsJson } = await begin.json();

	const attestation = await startRegistration({ optionsJSON: JSON.parse(optionsJson) });

	const finish = await fetch("/api/webauthn/register/finish", {
		method: "POST",
		credentials: "include",
		headers: { "Content-Type": "application/json" },
		body: JSON.stringify({ id, nickname, response: attestation }),
	});
	if (!finish.ok) throw await asError(finish, "Couldn't register that key.");
}

// Log in with a security key. Omit username for passwordless (discoverable key);
// pass a username to scope it as a second factor for that account.
export async function loginWithSecurityKey(username?: string) {
	const begin = await fetch("/api/webauthn/assert/begin", {
		method: "POST",
		headers: { "Content-Type": "application/json" },
		body: JSON.stringify({ username: username ?? null }),
	});
	if (!begin.ok) throw await asError(begin, "Couldn't start security-key login.");
	const { id, optionsJson } = await begin.json();

	const assertion = await startAuthentication({ optionsJSON: JSON.parse(optionsJson) });

	const finish = await fetch("/api/webauthn/assert/finish", {
		method: "POST",
		credentials: "include",
		headers: { "Content-Type": "application/json" },
		body: JSON.stringify({ id, response: assertion }),
	});
	if (!finish.ok) throw await asError(finish, "Security-key login failed.");
}

export async function listSecurityKeys(): Promise<SecurityKey[]> {
	const res = await fetch("/api/webauthn/credentials", { credentials: "include" });
	if (!res.ok) throw await asError(res, "Couldn't load security keys.");
	return res.json();
}

export async function deleteSecurityKey(id: string) {
	const res = await fetch(`/api/webauthn/credentials/${id}`, {
		method: "DELETE",
		credentials: "include",
	});
	if (!res.ok) throw await asError(res, "Couldn't remove that key.");
}

export async function getTwoFactorStatus(): Promise<{ enabled: boolean; hasKeys: boolean }> {
	const res = await fetch("/api/webauthn/two-factor", { credentials: "include" });
	if (!res.ok) throw await asError(res, "Couldn't load 2FA status.");
	return res.json();
}

export async function setTwoFactor(enabled: boolean) {
	const res = await fetch("/api/webauthn/two-factor", {
		method: "POST",
		credentials: "include",
		headers: { "Content-Type": "application/json" },
		body: JSON.stringify({ enabled }),
	});
	if (!res.ok) throw await asError(res, "Couldn't update 2FA.");
	return res.json();
}

/* ───────────────────────── Ephemeris ───────────────────────── */

export const getDashboard = () => request<DashboardSnapshot>("/api/dashboard");
export const listProjects = () => request<ProjectSummary[]>("/api/projects");
export const getProject = (id: string) =>
	request<ProjectSummary>(`/api/projects/${encodeURIComponent(id)}`);
export const getProjectGraph = (id: string) =>
	request<ProjectGraph>(`/api/projects/${encodeURIComponent(id)}/graph`);
export const getProjectEvents = (id: string) =>
	request<ProjectEventRecord[]>(`/api/projects/${encodeURIComponent(id)}/events?limit=100`);

export const createProject = (input: CreateProjectInput) =>
	request<ProjectRecord>("/api/projects", {
		method: "POST",
		body: JSON.stringify(input),
	});

export const updateProject = (id: string, input: Partial<CreateProjectInput>) =>
	request<ProjectRecord>(`/api/projects/${encodeURIComponent(id)}`, {
		method: "PATCH",
		body: JSON.stringify(input),
	});

export const createWorkItem = (projectId: string, input: CreateWorkItemInput) =>
	request<WorkItemRecord>(`/api/projects/${encodeURIComponent(projectId)}/work-items`, {
		method: "POST",
		body: JSON.stringify(input),
	});

export const updateWorkItem = (
	id: string,
	input: Partial<Pick<WorkItemRecord, "title" | "description" | "status" | "priority" | "progress" | "dueAt">>,
) =>
	request<WorkItemRecord>(`/api/work-items/${encodeURIComponent(id)}`, {
		method: "PATCH",
		body: JSON.stringify(input),
	});

export const deleteWorkItem = (id: string) =>
	request<void>(`/api/work-items/${encodeURIComponent(id)}`, { method: "DELETE" });

export const runIntelligence = (
	projectId: string,
	operation: "brief" | "plan" | "reconcile" | "next-actions" | "context-package",
	instruction = "",
	createProposal = true,
	appendFeatureCandidates = false,
) =>
	request<IntelligenceResult>(
		`/api/projects/${encodeURIComponent(projectId)}/intelligence/${operation}`,
		{
			method: "POST",
			body: JSON.stringify({ instruction, createProposal, appendFeatureCandidates }),
		},
	);

export const listProposals = (status?: ProposalStatus) =>
	request<ProposalRecord[]>(`/api/proposals${status ? `?status=${status}` : ""}`);
export const acceptProposal = (id: string) =>
	request<ProposalReviewResult>(`/api/proposals/${encodeURIComponent(id)}/accept`, { method: "POST" });
export const rejectProposal = (id: string, message?: string) =>
	request<ProposalReviewResult>(`/api/proposals/${encodeURIComponent(id)}/reject`, {
		method: "POST",
		body: JSON.stringify({ message }),
	});

export const getSystemStatus = () => request<SystemStatus>("/api/system/status");
export const getLlmProvider = () =>
	request<LlmProviderDescriptor>("/api/system/llm");
export const updateLlmProvider = (input: {
	provider: LlmProviderName | "environment";
	model?: string;
	endpoint?: string;
}) =>
	request<LlmProviderDescriptor>("/api/system/llm", {
		method: "PUT",
		body: JSON.stringify(input),
	});
export const testLlmProvider = () =>
	request<LlmProviderHealth>("/api/system/llm/test", { method: "POST" });
export const requestIndex = () =>
	request<{ queued: boolean }>("/api/system/index", { method: "POST" });

/* ───────────────────────── Pulse execution loop ───────────────────────── */

export const getPulse = () => request<PulseDashboardSnapshot>("/api/pulse");

export const planPulse = (input: PulsePlanInput) =>
	request<PulsePlanRecord>("/api/pulse/plan", {
		method: "POST",
		body: JSON.stringify(input),
	});

export const startPulse = (planId: string, recommendationId: string, objective?: string) =>
	request<PulseSessionDetail>("/api/pulse/sessions", {
		method: "POST",
		body: JSON.stringify({ planId, recommendationId, objective }),
	});

export const getPulseSession = (id: string) =>
	request<PulseSessionDetail>(`/api/pulse/sessions/${encodeURIComponent(id)}`);

export const logPulse = (
	id: string,
	input: { kind: PulseEntryKind; content: string; evidenceUri?: string; affectTaskStatus?: boolean },
) =>
	request<PulseEntryRecord>(`/api/pulse/sessions/${encodeURIComponent(id)}/entries`, {
		method: "POST",
		body: JSON.stringify(input),
	});

export const pausePulse = (id: string) =>
	request<PulseSessionDetail>(`/api/pulse/sessions/${encodeURIComponent(id)}/pause`, { method: "POST" });

export const resumePulse = (id: string) =>
	request<PulseSessionDetail>(`/api/pulse/sessions/${encodeURIComponent(id)}/resume`, { method: "POST" });

export const completePulse = (
	id: string,
	input: {
		outcome: Exclude<PulseOutcome, "abandoned">;
		summary: string;
		confirmTaskComplete?: boolean;
		generateReconciliation?: boolean;
		generateLogProposal?: boolean;
	},
) =>
	request<PulseCompletionResult>(`/api/pulse/sessions/${encodeURIComponent(id)}/complete`, {
		method: "POST",
		body: JSON.stringify(input),
	});

export const abandonPulse = (id: string, reason: string) =>
	request<PulseSessionDetail>(`/api/pulse/sessions/${encodeURIComponent(id)}/abandon`, {
		method: "POST",
		body: JSON.stringify({ reason }),
	});
