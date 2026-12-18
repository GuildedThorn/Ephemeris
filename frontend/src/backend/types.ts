export type User = {
	username: string;
	password: string;
};

export type UserUpdateRequest = {
	FirstName?: string;
	LastName?: string;
	Email?: string;
};

export type ProjectStatus =
	| "idea"
	| "active"
	| "paused"
	| "blocked"
	| "complete"
	| "archived";

export type ProjectHealth = "unknown" | "onTrack" | "atRisk" | "blocked" | "stale";
export type WorkItemKind =
	| "goal"
	| "milestone"
	| "task"
	| "decision"
	| "risk"
	| "blocker"
	| "artifact";
export type WorkItemStatus =
	| "proposed"
	| "planned"
	| "ready"
	| "inProgress"
	| "blocked"
	| "done"
	| "dropped";
export type EvidenceKind =
	| "note"
	| "improvement"
	| "commit"
	| "branch"
	| "workingTree"
	| "issue"
	| "pullRequest"
	| "ciRun"
	| "testResult"
	| "decision"
	| "agentRun"
	| "manual";
export type ProposalStatus = "pending" | "accepted" | "rejected" | "stale" | "failed";
export type PulseEnergy = "low" | "medium" | "high";
export type PulseMode = "balanced" | "quickWins" | "deepWork" | "unblock" | "ship";
export type PulseSessionStatus =
	| "preparing"
	| "active"
	| "paused"
	| "completing"
	| "completed"
	| "abandoned";
export type PulseOutcome = "completed" | "partial" | "blocked" | "pivoted" | "abandoned";
export type PulseEntryKind = "system" | "note" | "progress" | "evidence" | "blocker" | "decision";

export interface ProjectRecord {
	id: string;
	slug: string;
	name: string;
	summary: string;
	status: ProjectStatus;
	health: ProjectHealth;
	primarySourcePath?: string | null;
	repositoryPath?: string | null;
	repositoryUrl?: string | null;
	branch?: string | null;
	tags: string[];
	createdAt: string;
	updatedAt: string;
	lastActivityAt?: string | null;
}

export interface WorkItemRecord {
	id: string;
	projectId: string;
	parentId?: string | null;
	kind: WorkItemKind;
	title: string;
	description: string;
	status: WorkItemStatus;
	priority: number;
	progress: number;
	dueAt?: string | null;
	sourceUri?: string | null;
	sourceLine?: number | null;
	sourceKey?: string | null;
	origin: string;
	createdAt: string;
	updatedAt: string;
}

export interface RelationshipRecord {
	id: string;
	projectId: string;
	fromId: string;
	toId: string;
	kind: string;
	summary: string;
	createdAt: string;
}

export interface EvidenceRecord {
	id: string;
	projectId: string;
	kind: EvidenceKind;
	title: string;
	summary: string;
	sourceUri: string;
	sourceRef?: string | null;
	contentHash: string;
	metadataJson: string;
	observedAt: string;
	indexedAt: string;
}

export interface ProjectEventRecord {
	sequence: number;
	streamId: string;
	projectId?: string | null;
	kind: string;
	actor: string;
	payloadJson: string;
	createdAt: string;
}

export interface AgentRunRecord {
	id: string;
	projectId: string;
	operation: string;
	provider: string;
	model: string;
	prompt: string;
	response: string;
	evidenceIds: string[];
	usedFallback: boolean;
	inputTokens: number;
	outputTokens: number;
	startedAt: string;
	finishedAt: string;
}

export interface ProposalRecord {
	id: string;
	projectId: string;
	kind: "plan" | "reconcile" | "markdownWrite" | "pulseLog";
	status: ProposalStatus;
	title: string;
	summary: string;
	targetPath: string;
	baseHash: string;
	beforeContent: string;
	afterContent: string;
	diff: string;
	agentRunId?: string | null;
	createdBy: string;
	createdAt: string;
	reviewedAt?: string | null;
	reviewMessage?: string | null;
}

export interface IndexRunRecord {
	id: string;
	trigger: string;
	status: string;
	projectsSeen: number;
	documentsSeen: number;
	repositoriesSeen: number;
	evidenceChanged: number;
	warnings: string[];
	startedAt: string;
	finishedAt?: string | null;
}

export interface ProjectMetrics {
	goals: number;
	milestones: number;
	openTasks: number;
	completedTasks: number;
	blockers: number;
	risks: number;
	decisions: number;
	evidence: number;
	progress: number;
}

export interface ProjectSummary {
	project: ProjectRecord;
	metrics: ProjectMetrics;
	nextActions: WorkItemRecord[];
	attention: WorkItemRecord[];
}

export interface ProjectGraph {
	project: ProjectRecord;
	nodes: WorkItemRecord[];
	edges: RelationshipRecord[];
	evidence: EvidenceRecord[];
	agentRuns: AgentRunRecord[];
}

export interface DashboardSnapshot {
	projects: ProjectSummary[];
	activeProjects: number;
	openTasks: number;
	blockers: number;
	pendingProposals: number;
	nextActions: WorkItemRecord[];
	recentEvents: ProjectEventRecord[];
	lastIndexRun?: IndexRunRecord | null;
	generatedAt: string;
}

export interface IntelligenceResult {
	operation: string;
	projectId: string;
	markdown: string;
	citations: Record<string, string>;
	run: AgentRunRecord;
	proposal?: ProposalRecord | null;
}

export interface ProposalReviewResult {
	success: boolean;
	message: string;
	proposal?: ProposalRecord | null;
}

export interface PulseScoreBreakdown {
	leverage: number;
	urgency: number;
	readiness: number;
	timeFit: number;
	energyFit: number;
	momentum: number;
	evidenceConfidence: number;
	penalty: number;
	total: number;
}

export interface PulseCitation {
	key: string;
	label: string;
	sourceUri: string;
	kind?: EvidenceKind | null;
}

export interface PulseRecommendation {
	id: string;
	rank: number;
	projectId: string;
	projectSlug: string;
	projectName: string;
	workItemId?: string | null;
	workItemKind?: WorkItemKind | null;
	title: string;
	objective: string;
	score: number;
	estimateMinutes: number;
	confidence: number;
	whyNow: string;
	firstStep: string;
	definitionOfDone: string;
	breakdown: PulseScoreBreakdown;
	reasons: string[];
	warnings: string[];
	citations: PulseCitation[];
}

export interface PulsePlanRecord {
	id: string;
	actor: string;
	availableMinutes: number;
	energy: PulseEnergy;
	mode: PulseMode;
	direction: string;
	projectFilter?: string | null;
	candidateCount: number;
	excludedCount: number;
	recommendations: PulseRecommendation[];
	generatedAt: string;
}

export interface PulseSessionRecord {
	id: string;
	planId?: string | null;
	recommendationId?: string | null;
	projectId: string;
	workItemId?: string | null;
	title: string;
	objective: string;
	status: PulseSessionStatus;
	energy: PulseEnergy;
	mode: PulseMode;
	availableMinutes: number;
	plannedMinutes: number;
	recommendationScore: number;
	contextMarkdown: string;
	contextAgentRunId?: string | null;
	reconcileAgentRunId?: string | null;
	reconcileProposalId?: string | null;
	logProposalId?: string | null;
	outcome?: PulseOutcome | null;
	closingSummary: string;
	createdBy: string;
	startedAt: string;
	targetEndAt: string;
	pausedAt?: string | null;
	pausedSeconds: number;
	completedAt?: string | null;
	createdAt: string;
	updatedAt: string;
}

export interface PulseEntryRecord {
	id: string;
	sessionId: string;
	projectId: string;
	kind: PulseEntryKind;
	content: string;
	evidenceUri?: string | null;
	createdBy: string;
	createdAt: string;
}

export interface PulseSessionDetail {
	session: PulseSessionRecord;
	project: ProjectRecord;
	workItem?: WorkItemRecord | null;
	entries: PulseEntryRecord[];
}

export interface PulseDashboardSnapshot {
	activeSession?: PulseSessionDetail | null;
	recentSessions: PulseSessionRecord[];
	lastPlan?: PulsePlanRecord | null;
	sessionsToday: number;
	completedToday: number;
	focusMinutesToday: number;
	streakDays: number;
	generatedAt: string;
}

export interface PulseCompletionResult {
	session: PulseSessionDetail;
	reconciliation?: IntelligenceResult | null;
	logProposal?: ProposalRecord | null;
}

export interface PulsePlanInput {
	availableMinutes: number;
	energy: PulseEnergy;
	mode: PulseMode;
	direction?: string;
	project?: string;
}

export type LlmProviderName =
	| "disabled"
	| "ollama"
	| "claude"
	| "codex"
	| "openai-compatible";

export interface LlmProviderDescriptor {
	provider: LlmProviderName;
	model: string;
	endpoint: string;
	source: "saved" | "environment" | "default";
	available: boolean;
	detail: string;
}

export interface LlmProviderHealth {
	success: boolean;
	message: string;
}

export interface SystemStatus {
	product: string;
	version: string;
	database: string;
	index: { running: boolean; runId?: string | null; status: string; startedAt?: string | null };
	lastIndexRun?: IndexRunRecord | null;
	llmAvailable: boolean;
	llmProvider?: LlmProviderDescriptor;
	sources?: {
		vaultRoot?: string | null;
		vaultFolders: string[];
		gitRepositories: string[];
		githubEnabled: boolean;
	};
	integrationDescriptor?: string;
	generatedAt: string;
}

export interface CreateProjectInput {
	name: string;
	summary?: string;
	status?: ProjectStatus;
	primarySourcePath?: string;
	repositoryPath?: string;
	repositoryUrl?: string;
	tags?: string[];
}

export interface CreateWorkItemInput {
	parentId?: string;
	kind: WorkItemKind;
	title: string;
	description?: string;
	status?: WorkItemStatus;
	priority?: number;
	progress?: number;
	dueAt?: string;
}
