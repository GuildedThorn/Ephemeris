import { useCallback, useEffect, useMemo, useState } from "react";
import { Link, useParams, useSearchParams } from "react-router-dom";
import ReactMarkdown from "react-markdown";
import remarkGfm from "remark-gfm";
import {
	ArrowLeft,
	Ban,
	BookOpen,
	BrainCircuit,
	CircleDot,
	Compass,
	ExternalLink,
	GitBranch,
	History,
	LayoutDashboard,
	Lightbulb,
	ListChecks,
	Network,
	Radar,
	Route,
	ShieldAlert,
	Sparkles,
	Target,
	X,
	type LucideIcon,
} from "lucide-react";
import { getProject, getProjectEvents, getProjectGraph } from "@backend/api";
import type {
	EvidenceKind,
	ProjectEventRecord,
	ProjectGraph,
	ProjectSummary,
	WorkItemKind,
	WorkItemRecord,
} from "@backend/types";
import { IntelligencePanel } from "@components/ephemeris/IntelligencePanel";
import { ProjectGraphView } from "@components/ephemeris/ProjectGraph";
import { WorkItemBoard } from "@components/ephemeris/WorkItemBoard";
import {
	EmptyState,
	ErrorState,
	EvidenceIcon,
	HealthBadge,
	KindIcon,
	LiveIndicator,
	LoadingState,
	PriorityMarks,
	ProgressBar,
	StatusBadge,
	formatRelative,
	humanize,
} from "@components/ephemeris/Primitives";
import { useEphemerisLive } from "@lib/useEphemerisLive";
import { cn } from "@lib/utils";

type Tab = "overview" | "plan" | "graph" | "evidence" | "memory";
const tabs: { id: Tab; label: string; icon: typeof LayoutDashboard }[] = [
	{ id: "overview", label: "Overview", icon: LayoutDashboard },
	{ id: "plan", label: "Plan", icon: ListChecks },
	{ id: "graph", label: "Graph", icon: Network },
	{ id: "evidence", label: "Evidence", icon: BookOpen },
	{ id: "memory", label: "Memory", icon: History },
];

function ItemList({
	title,
	icon: Icon,
	items,
	empty,
	onSelect,
}: {
	title: string;
	icon: typeof Target;
	items: WorkItemRecord[];
	empty: string;
	onSelect: (item: WorkItemRecord) => void;
}) {
	return (
		<section className="rounded-2xl border border-border bg-card text-left shadow-sm">
			<header className="flex items-center justify-between border-b border-border px-5 py-4">
				<div className="flex items-center gap-2">
					<Icon className="h-4 w-4 text-primary" />
					<h2 className="text-sm font-semibold">{title}</h2>
				</div>
				<span className="font-mono text-[10px] text-muted-foreground">
					{items.length}
				</span>
			</header>
			{items.length === 0 ? (
				<div className="px-5 py-8 text-center text-xs text-muted-foreground">
					{empty}
				</div>
			) : (
				<div className="divide-y divide-border">
					{items.map((item) => (
						<button
							key={item.id}
							type="button"
							onClick={() => onSelect(item)}
							className="flex w-full items-start gap-3 px-5 py-3.5 text-left hover:bg-muted/40"
						>
							<div className="mt-0.5 rounded-lg bg-primary/10 p-1.5 text-primary">
								<KindIcon kind={item.kind} className="h-3.5 w-3.5" />
							</div>
							<div className="min-w-0 flex-1">
								<div className="text-xs font-medium leading-5">
									{item.title}
								</div>
								<div className="mt-1 flex items-center gap-2">
									<StatusBadge status={item.status} />
									<PriorityMarks priority={item.priority} />
									{item.dueAt && (
										<span className="text-[9px] text-muted-foreground">
											due {formatRelative(item.dueAt)}
										</span>
									)}
								</div>
							</div>
						</button>
					))}
				</div>
			)}
		</section>
	);
}

function parsePayload(payload: string) {
	try {
		return JSON.parse(payload) as Record<string, unknown>;
	} catch {
		return {};
	}
}

export default function ProjectWorkspace() {
	const { id = "" } = useParams();
	const [params, setParams] = useSearchParams();
	const tab = (
		tabs.some((item) => item.id === params.get("tab"))
			? params.get("tab")
			: "overview"
	) as Tab;
	const [summary, setSummary] = useState<ProjectSummary | null>(null);
	const [graph, setGraph] = useState<ProjectGraph | null>(null);
	const [events, setEvents] = useState<ProjectEventRecord[]>([]);
	const [selected, setSelected] = useState<WorkItemRecord | null>(null);
	const [evidenceKind, setEvidenceKind] = useState<EvidenceKind | "all">("all");
	const [error, setError] = useState<string | null>(null);
	const load = useCallback(() => {
		Promise.all([getProject(id), getProjectGraph(id), getProjectEvents(id)])
			.then(([project, projectGraph, projectEvents]) => {
				setSummary(project);
				setGraph(projectGraph);
				setEvents(projectEvents);
				setError(null);
			})
			.catch((reason) =>
				setError(
					reason instanceof Error
						? reason.message
						: "Could not load project memory.",
				),
			);
	}, [id]);
	useEffect(load, [load]);
	const { live } = useEphemerisLive(load);

	const grouped = useMemo(() => {
		const result = new Map<WorkItemKind, WorkItemRecord[]>();
		for (const item of graph?.nodes ?? [])
			result.set(item.kind, [...(result.get(item.kind) ?? []), item]);
		return result;
	}, [graph]);
	const filteredEvidence = useMemo(
		() =>
			graph?.evidence.filter(
				(item) => evidenceKind === "all" || item.kind === evidenceKind,
			) ?? [],
		[graph, evidenceKind],
	);

	if (error && (!summary || !graph))
		return <ErrorState message={error} retry={load} />;
	if (!summary || !graph)
		return <LoadingState label="Resolving project orbit…" />;
	const { project, metrics } = summary;
	const goals = grouped.get("goal") ?? [];
	const milestones = grouped.get("milestone") ?? [];
	const attention = [
		...(grouped.get("blocker") ?? []),
		...(grouped.get("risk") ?? []),
	];
	const decisions = grouped.get("decision") ?? [];
	const overviewMetrics: Array<[string, number, LucideIcon]> = [
		["Goals", metrics.goals, Compass],
		["Milestones", metrics.milestones, Route],
		["Open", metrics.openTasks, ListChecks],
		["Done", metrics.completedTasks, CircleDot],
		["Blockers", metrics.blockers, Ban],
		["Risks", metrics.risks, ShieldAlert],
		["Decisions", metrics.decisions, Lightbulb],
		["Evidence", metrics.evidence, Radar],
	];

	return (
		<div className="page space-y-6">
			<div className="text-left">
				<Link
					to="/projects"
					className="inline-flex items-center gap-1.5 text-xs text-muted-foreground hover:text-primary"
				>
					<ArrowLeft className="h-3.5 w-3.5" /> Project systems
				</Link>
			</div>
			<header className="relative overflow-hidden rounded-3xl border border-border bg-card px-5 py-6 text-left shadow-sm sm:px-7">
				<div className="pointer-events-none absolute -right-24 -top-32 h-72 w-72 rounded-full bg-primary/10 blur-3xl" />
				<div className="relative flex flex-col gap-6 lg:flex-row lg:items-end lg:justify-between">
					<div className="min-w-0">
						<div className="mb-3 flex flex-wrap items-center gap-2">
							<HealthBadge health={project.health} />
							<span className="rounded-full bg-muted px-2 py-1 font-mono text-[10px] uppercase tracking-wider text-muted-foreground">
								{project.status}
							</span>
							{project.branch && (
								<span className="inline-flex items-center gap-1 font-mono text-[10px] text-muted-foreground">
									<GitBranch className="h-3 w-3" /> {project.branch}
								</span>
							)}
							<LiveIndicator live={live} />
						</div>
						<h1 className="truncate text-3xl font-semibold tracking-[-0.045em] sm:text-4xl">
							{project.name}
						</h1>
						<p className="mt-3 max-w-3xl text-sm leading-6 text-muted-foreground">
							{project.summary ||
								"No durable project intent has been written yet."}
						</p>
						<div className="mt-4 flex flex-wrap gap-2">
							{project.tags.map((tag) => (
								<span
									key={tag}
									className="rounded-md bg-muted px-2 py-1 font-mono text-[9px] text-muted-foreground"
								>
									#{tag}
								</span>
							))}
						</div>
					</div>
					<div className="flex shrink-0 items-center gap-3">
						<div className="hidden text-right sm:block">
							<div className="font-mono text-3xl font-semibold">
								{metrics.progress}%
							</div>
							<div className="text-[10px] uppercase tracking-wider text-muted-foreground">
								execution complete
							</div>
						</div>
						<IntelligencePanel
							projectId={project.id}
							projectName={project.name}
						/>
					</div>
				</div>
			</header>

			<nav
				className="flex gap-1 overflow-x-auto rounded-xl border border-border bg-card p-1 shadow-sm"
				aria-label="Project sections"
			>
				{tabs.map(({ id: tabId, label, icon: Icon }) => (
					<button
						key={tabId}
						type="button"
						onClick={() =>
							setParams(tabId === "overview" ? {} : { tab: tabId })
						}
						className={cn(
							"flex min-w-max items-center gap-2 rounded-lg px-3.5 py-2 text-xs font-medium transition",
							tab === tabId
								? "bg-primary text-primary-foreground shadow-sm"
								: "text-muted-foreground hover:bg-muted hover:text-foreground",
						)}
					>
						<Icon className="h-3.5 w-3.5" />
						{label}
					</button>
				))}
			</nav>

			{tab === "overview" && (
				<div className="space-y-6">
					<section className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4 xl:grid-cols-8">
						{overviewMetrics.map(([label, value, Icon]) => (
							<div
								key={String(label)}
								className="rounded-xl border border-border bg-card p-3 text-left"
							>
								<Icon className="h-3.5 w-3.5 text-primary" />
								<div className="mt-3 font-mono text-xl font-semibold">
									{String(value)}
								</div>
								<div className="mt-0.5 text-[9px] uppercase tracking-wider text-muted-foreground">
									{String(label)}
								</div>
							</div>
						))}
					</section>
					<div className="grid gap-6 xl:grid-cols-2">
						<ItemList
							title="Goals"
							icon={Target}
							items={goals}
							empty="No goals extracted yet."
							onSelect={setSelected}
						/>
						<ItemList
							title="Milestone trajectory"
							icon={Route}
							items={milestones}
							empty="No milestones extracted yet."
							onSelect={setSelected}
						/>
					</div>
					<div className="grid gap-6 xl:grid-cols-[0.85fr_1.15fr]">
						<ItemList
							title="Attention required"
							icon={Ban}
							items={attention}
							empty="No active blockers or risks."
							onSelect={setSelected}
						/>
						<ItemList
							title="Decision record"
							icon={Lightbulb}
							items={decisions}
							empty="No decisions recorded yet."
							onSelect={setSelected}
						/>
					</div>
				</div>
			)}

			{tab === "plan" && (
				<section className="rounded-2xl border border-border bg-card p-4 shadow-sm sm:p-5">
					<div className="mb-5 flex items-center justify-between text-left">
						<div>
							<h2 className="text-base font-semibold">Execution board</h2>
							<p className="mt-1 text-xs text-muted-foreground">
								Manual changes are immediate. LLM-authored plans require review
								unless Auto-add is explicitly enabled.
							</p>
						</div>
						<div className="hidden w-40 sm:block">
							<div className="mb-1.5 flex justify-between text-[9px] text-muted-foreground">
								<span>Progress</span>
								<span>{metrics.progress}%</span>
							</div>
							<ProgressBar value={metrics.progress} />
						</div>
					</div>
					<WorkItemBoard
						projectId={project.id}
						items={graph.nodes}
						onChanged={load}
					/>
				</section>
			)}

			{tab === "graph" && (
				<section>
					<div className="mb-4 flex items-end justify-between text-left">
						<div>
							<h2 className="text-base font-semibold">Project graph</h2>
							<p className="mt-1 text-xs text-muted-foreground">
								Hierarchy and dependencies across goals, milestones, tasks,
								risks, decisions, and artifacts.
							</p>
						</div>
						<div className="hidden font-mono text-[10px] text-muted-foreground sm:block">
							{graph.nodes.length} bodies · {graph.edges.length} flight paths
						</div>
					</div>
					<ProjectGraphView graph={graph} onSelect={setSelected} />
				</section>
			)}

			{tab === "evidence" && (
				<section className="space-y-4">
					<div className="flex flex-col gap-3 text-left sm:flex-row sm:items-end sm:justify-between">
						<div>
							<h2 className="text-base font-semibold">Evidence ledger</h2>
							<p className="mt-1 text-xs text-muted-foreground">
								What Ephemeris knows, where it came from, and when it was
								observed.
							</p>
						</div>
						<select
							value={evidenceKind}
							onChange={(event) =>
								setEvidenceKind(event.target.value as EvidenceKind | "all")
							}
							className="rounded-lg border border-border bg-card px-3 py-2 text-xs"
						>
							<option value="all">All evidence</option>
							{Array.from(new Set(graph.evidence.map((item) => item.kind))).map(
								(kind) => (
									<option key={kind} value={kind}>
										{humanize(kind)}
									</option>
								),
							)}
						</select>
					</div>
					{filteredEvidence.length === 0 ? (
						<EmptyState
							icon={BookOpen}
							title="No evidence in this filter"
							copy="Run indexing to collect notes, commits, branches, issues, CI, and test results."
						/>
					) : (
						<div className="overflow-hidden rounded-2xl border border-border bg-card text-left shadow-sm">
							<div className="divide-y divide-border">
								{filteredEvidence.map((item) => {
									const external = /^https?:\/\//.test(item.sourceUri);
									return (
										<article
											key={item.id}
											className="grid gap-3 px-5 py-4 hover:bg-muted/30 sm:grid-cols-[auto_1fr_auto]"
										>
											<div className="rounded-lg bg-primary/10 p-2 text-primary">
												<EvidenceIcon kind={item.kind} />
											</div>
											<div className="min-w-0">
												<div className="flex items-center gap-2">
													<h3 className="truncate text-xs font-semibold">
														{item.title}
													</h3>
													<span className="rounded bg-muted px-1.5 py-0.5 font-mono text-[9px] text-muted-foreground">
														{humanize(item.kind)}
													</span>
												</div>
												{item.summary && (
													<p className="mt-1 line-clamp-2 text-[11px] leading-5 text-muted-foreground">
														{item.summary}
													</p>
												)}
												<div className="mt-2 truncate font-mono text-[9px] text-muted-foreground">
													{item.sourceUri}
													{item.sourceRef ? ` · ${item.sourceRef}` : ""}
												</div>
											</div>
											<div className="flex items-center gap-2 text-[9px] text-muted-foreground sm:flex-col sm:items-end">
												<span>{formatRelative(item.observedAt)}</span>
												{external && (
													<a
														href={item.sourceUri}
														target="_blank"
														rel="noreferrer"
														className="inline-flex items-center gap-1 text-primary"
													>
														Open <ExternalLink className="h-3 w-3" />
													</a>
												)}
											</div>
										</article>
									);
								})}
							</div>
						</div>
					)}
				</section>
			)}

			{tab === "memory" && (
				<div className="grid gap-6 xl:grid-cols-[1.1fr_0.9fr]">
					<section className="rounded-2xl border border-border bg-card text-left shadow-sm">
						<header className="border-b border-border px-5 py-4">
							<h2 className="text-sm font-semibold">Agent runs</h2>
							<p className="mt-1 text-[10px] text-muted-foreground">
								Durable briefs, plans, reconciliations, and handoffs.
							</p>
						</header>
						{graph.agentRuns.length === 0 ? (
							<div className="px-5 py-10 text-center text-xs text-muted-foreground">
								No agent memory yet. Ask Ephemeris for a brief.
							</div>
						) : (
							<div className="divide-y divide-border">
								{graph.agentRuns.map((run) => (
									<details key={run.id} className="group px-5 py-4">
										<summary className="flex cursor-pointer list-none items-center gap-3">
											<div className="rounded-lg bg-primary/10 p-2 text-primary">
												<BrainCircuit className="h-4 w-4" />
											</div>
											<div className="min-w-0 flex-1">
												<div className="text-xs font-semibold">
													{humanize(run.operation)}
												</div>
												<div className="mt-0.5 text-[9px] text-muted-foreground">
													{run.model} · {formatRelative(run.finishedAt)} ·{" "}
													{run.evidenceIds.length} citations
												</div>
											</div>
											<Sparkles className="h-3.5 w-3.5 text-muted-foreground" />
										</summary>
										<div className="prose prose-sm mt-4 max-w-none border-l border-border pl-5 dark:prose-invert">
											<ReactMarkdown remarkPlugins={[remarkGfm]}>
												{run.response}
											</ReactMarkdown>
										</div>
									</details>
								))}
							</div>
						)}
					</section>
					<section className="rounded-2xl border border-border bg-card text-left shadow-sm">
						<header className="border-b border-border px-5 py-4">
							<h2 className="text-sm font-semibold">Event stream</h2>
							<p className="mt-1 text-[10px] text-muted-foreground">
								Append-only project history.
							</p>
						</header>
						<div className="max-h-[720px] divide-y divide-border overflow-y-auto">
							{events.map((event) => {
								const payload = parsePayload(event.payloadJson);
								return (
									<div key={event.sequence} className="flex gap-3 px-5 py-3.5">
										<div className="mt-1 h-2 w-2 shrink-0 rounded-full bg-primary/60" />
										<div className="min-w-0">
											<div className="text-[11px] font-medium">
												{humanize(event.kind)}
											</div>
											<div className="mt-0.5 truncate text-[9px] text-muted-foreground">
												{event.actor} · {formatRelative(event.createdAt)}
												{typeof payload.title === "string"
													? ` · ${payload.title}`
													: ""}
											</div>
										</div>
										<span className="ml-auto font-mono text-[9px] text-muted-foreground">
											#{event.sequence}
										</span>
									</div>
								);
							})}
							{events.length === 0 && (
								<div className="px-5 py-10 text-center text-xs text-muted-foreground">
									No events recorded.
								</div>
							)}
						</div>
					</section>
				</div>
			)}

			{selected && (
				<div
					className="fixed inset-0 z-[70] flex justify-end bg-slate-950/30"
					role="dialog"
					aria-modal="true"
				>
					<button
						type="button"
						onClick={() => setSelected(null)}
						className="absolute inset-0 cursor-default"
						aria-label="Close detail"
					/>
					<aside className="relative h-full w-full max-w-md overflow-y-auto border-l border-border bg-background p-6 text-left shadow-2xl">
						<div className="flex items-center justify-between">
							<div className="flex items-center gap-2 text-primary">
								<KindIcon kind={selected.kind} />
								<span className="eyebrow text-primary">{selected.kind}</span>
							</div>
							<button
								type="button"
								onClick={() => setSelected(null)}
								className="rounded-lg p-2 hover:bg-muted"
							>
								<X className="h-4 w-4" />
							</button>
						</div>
						<h2 className="mt-6 text-2xl font-semibold tracking-tight">
							{selected.title}
						</h2>
						<div className="mt-3 flex items-center gap-2">
							<StatusBadge status={selected.status} />
							<PriorityMarks priority={selected.priority} />
						</div>
						{selected.description && (
							<p className="mt-5 whitespace-pre-wrap text-sm leading-6 text-muted-foreground">
								{selected.description}
							</p>
						)}
						<dl className="mt-8 space-y-4 border-t border-border pt-5 text-xs">
							<div className="flex justify-between gap-5">
								<dt className="text-muted-foreground">Origin</dt>
								<dd className="font-mono">{selected.origin}</dd>
							</div>
							<div className="flex justify-between gap-5">
								<dt className="text-muted-foreground">Progress</dt>
								<dd>{selected.progress}%</dd>
							</div>
							<div className="flex justify-between gap-5">
								<dt className="text-muted-foreground">Updated</dt>
								<dd>{formatRelative(selected.updatedAt)}</dd>
							</div>
							{selected.sourceUri && (
								<div className="space-y-2">
									<dt className="text-muted-foreground">Evidence source</dt>
									<dd className="break-all rounded-lg bg-muted p-3 font-mono text-[10px]">
										{selected.sourceUri}
										{selected.sourceLine ? `:${selected.sourceLine}` : ""}
									</dd>
								</div>
							)}
						</dl>
					</aside>
				</div>
			)}
		</div>
	);
}
