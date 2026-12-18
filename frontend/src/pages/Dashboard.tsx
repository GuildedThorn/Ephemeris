import { useCallback, useEffect, useMemo, useState } from "react";
import { Link } from "react-router-dom";
import {
	Activity,
	ArrowUpRight,
	Ban,
	CheckCircle2,
	Clock3,
	FileDiff,
	ListChecks,
	Orbit,
	Radar,
	RefreshCw,
	Sparkles,
	Zap,
} from "lucide-react";
import { getDashboard, requestIndex } from "@backend/api";
import type { DashboardSnapshot, ProjectSummary } from "@backend/types";
import { Button } from "@components/ui/Button";
import {
	EmptyState,
	ErrorState,
	HealthBadge,
	KindIcon,
	LiveIndicator,
	LoadingState,
	PageHeading,
	PriorityMarks,
	ProgressBar,
	formatRelative,
	humanize,
} from "@components/ephemeris/Primitives";
import { useEphemerisLive } from "@lib/useEphemerisLive";

function ProjectCard({ summary }: { summary: ProjectSummary }) {
	const { project, metrics } = summary;
	return (
		<Link to={`/projects/${project.slug}`} className="group relative overflow-hidden rounded-2xl border border-border bg-card p-5 text-left shadow-sm transition hover:-translate-y-0.5 hover:border-primary/30 hover:shadow-lg">
			<div className="absolute inset-x-0 top-0 h-px bg-gradient-to-r from-transparent via-primary/60 to-transparent opacity-0 transition group-hover:opacity-100" />
			<div className="flex items-start justify-between gap-3"><div className="min-w-0"><div className="mb-2 flex items-center gap-2"><HealthBadge health={project.health} /><span className="font-mono text-[10px] uppercase tracking-wider text-muted-foreground">{project.status}</span></div><h2 className="truncate text-lg font-semibold tracking-tight">{project.name}</h2></div><ArrowUpRight className="h-4 w-4 shrink-0 text-muted-foreground transition group-hover:-translate-y-0.5 group-hover:translate-x-0.5 group-hover:text-primary" /></div>
			<p className="mt-2 line-clamp-2 min-h-10 text-xs leading-5 text-muted-foreground">{project.summary || "Indexed project memory awaiting its first brief."}</p>
			<div className="mt-5"><div className="mb-2 flex items-center justify-between text-[10px]"><span className="text-muted-foreground">Execution progress</span><span className="font-mono font-semibold">{metrics.progress}%</span></div><ProgressBar value={metrics.progress} /></div>
			<div className="mt-4 grid grid-cols-4 divide-x divide-border border-t border-border pt-4 text-center"><div><div className="font-mono text-sm font-semibold">{metrics.openTasks}</div><div className="text-[9px] uppercase tracking-wider text-muted-foreground">Open</div></div><div><div className="font-mono text-sm font-semibold">{metrics.milestones}</div><div className="text-[9px] uppercase tracking-wider text-muted-foreground">Milestones</div></div><div><div className="font-mono text-sm font-semibold text-rose-500">{metrics.blockers}</div><div className="text-[9px] uppercase tracking-wider text-muted-foreground">Blocks</div></div><div><div className="font-mono text-sm font-semibold">{metrics.evidence}</div><div className="text-[9px] uppercase tracking-wider text-muted-foreground">Evidence</div></div></div>
			<div className="mt-4 flex items-center justify-between text-[10px] text-muted-foreground"><span className="truncate font-mono">{project.branch || project.tags[0] || "local memory"}</span><span>{formatRelative(project.lastActivityAt)}</span></div>
		</Link>
	);
}

export default function Dashboard() {
	const [data, setData] = useState<DashboardSnapshot | null>(null);
	const [error, setError] = useState<string | null>(null);
	const [indexing, setIndexing] = useState(false);
	const load = useCallback(() => {
		getDashboard().then((snapshot) => { setData(snapshot); setError(null); }).catch((reason) => setError(reason instanceof Error ? reason.message : "Could not load mission control."));
	}, []);
	useEffect(load, [load]);
	const { live } = useEphemerisLive(load);
	const projectsById = useMemo(() => new Map(data?.projects.map((item) => [item.project.id, item.project]) ?? []), [data]);

	if (error && !data) return <ErrorState message={error} retry={load} />;
	if (!data) return <LoadingState />;
	const attention = data.projects.flatMap((project) => project.attention.map((item) => ({ item, project: project.project }))).slice(0, 7);

	const runIndex = async () => {
		setIndexing(true);
		try { await requestIndex(); } catch (reason) { setError(reason instanceof Error ? reason.message : "Could not queue indexing."); }
		finally { window.setTimeout(() => setIndexing(false), 1000); }
	};

	return (
		<div className="page space-y-8">
			<PageHeading eyebrow="Operational memory" title="Mission control" description="The current truth across your vault, repositories, tests, decisions, and agent work." actions={<><LiveIndicator live={live} /><Button variant="outline" size="sm" onClick={() => void runIndex()} disabled={indexing}><RefreshCw className={`h-3.5 w-3.5 ${indexing ? "animate-spin" : ""}`} /> Re-index</Button></>} />

			{error && <div className="rounded-xl border border-destructive/20 bg-destructive/10 px-4 py-3 text-sm text-destructive">{error}</div>}
			<Link to="/pulse" className="group relative flex flex-col gap-5 overflow-hidden rounded-2xl border border-cyan-400/20 bg-[#090f20] p-5 text-left text-slate-100 shadow-sm sm:flex-row sm:items-center sm:justify-between sm:p-6"><div className="pointer-events-none absolute -right-8 -top-24 h-48 w-48 rounded-full bg-cyan-400/15 blur-3xl" /><div className="relative flex items-center gap-4"><div className="rounded-2xl border border-cyan-300/20 bg-cyan-300/10 p-3 text-cyan-300"><Zap className="h-5 w-5" /></div><div><div className="font-mono text-[10px] uppercase tracking-[0.17em] text-cyan-300">Open daily execution loop</div><h2 className="mt-1 text-lg font-semibold tracking-tight">What is the highest-leverage thing you can finish tonight?</h2><p className="mt-1 text-xs text-slate-400">Give Pulse your time and energy. Leave with a cited mission, agent package, and end-of-night reconciliation.</p></div></div><span className="relative inline-flex shrink-0 items-center gap-2 text-xs font-semibold text-cyan-300">Calculate Pulse <ArrowUpRight className="h-4 w-4 transition group-hover:-translate-y-0.5 group-hover:translate-x-0.5" /></span></Link>
			<section className="grid gap-3 sm:grid-cols-2 xl:grid-cols-5">
				{[
					{ label: "Active systems", value: data.activeProjects, icon: Orbit, detail: `${data.projects.length} remembered` },
					{ label: "Open tasks", value: data.openTasks, icon: ListChecks, detail: `${data.nextActions.length} surfaced now` },
					{ label: "Blockers", value: data.blockers, icon: Ban, detail: data.blockers ? "Needs intervention" : "No eclipses" },
					{ label: "Proposals", value: data.pendingProposals, icon: FileDiff, detail: "Awaiting your decision" },
					{ label: "Evidence delta", value: data.lastIndexRun?.evidenceChanged ?? 0, icon: Radar, detail: data.lastIndexRun ? formatRelative(data.lastIndexRun.finishedAt) : "Not indexed" },
				].map(({ label, value, icon: Icon, detail }) => <div key={label} className="rounded-2xl border border-border bg-card p-4 text-left shadow-sm"><div className="flex items-center justify-between"><span className="text-[10px] font-semibold uppercase tracking-wider text-muted-foreground">{label}</span><Icon className="h-4 w-4 text-primary" /></div><div className="mt-3 font-mono text-3xl font-semibold tracking-tight">{value}</div><div className="mt-1 text-[10px] text-muted-foreground">{detail}</div></div>)}
			</section>

			<section><div className="mb-4 flex items-center justify-between"><div className="text-left"><h2 className="text-lg font-semibold">Project systems</h2><p className="text-xs text-muted-foreground">Sorted by state and recent evidence.</p></div><Link to="/projects" className="text-xs font-semibold text-primary">All projects →</Link></div>{data.projects.length === 0 ? <EmptyState icon={Orbit} title="The sky is empty—for a moment" copy="Run the indexer to discover projects from 07 Projects, 08 Improvements, and configured Git repositories." action={<Button onClick={() => void runIndex()}><Radar className="h-4 w-4" /> Discover projects</Button>} /> : <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">{data.projects.slice(0, 6).map((project) => <ProjectCard key={project.project.id} summary={project} />)}</div>}</section>

		<div className="grid gap-6 xl:grid-cols-[1.15fr_0.85fr]">
			<section className="rounded-2xl border border-border bg-card text-left shadow-sm"><header className="flex items-center justify-between border-b border-border px-5 py-4"><div><h2 className="text-sm font-semibold">Tonight queue</h2><p className="mt-0.5 text-[10px] text-muted-foreground">Highest leverage across every active project</p></div><Sparkles className="h-4 w-4 text-primary" /></header>{data.nextActions.length === 0 ? <div className="px-5 py-10 text-center text-xs text-muted-foreground">No executable next actions surfaced yet.</div> : <div className="divide-y divide-border">{data.nextActions.slice(0, 7).map((item, index) => { const project = projectsById.get(item.projectId); return <Link key={item.id} to={`/projects/${project?.slug ?? item.projectId}`} className="group flex items-center gap-3 px-5 py-3.5 hover:bg-muted/40"><span className="font-mono text-[10px] text-muted-foreground">{String(index + 1).padStart(2, "0")}</span><div className="rounded-lg bg-primary/10 p-2 text-primary"><KindIcon kind={item.kind} className="h-3.5 w-3.5" /></div><div className="min-w-0 flex-1"><div className="truncate text-xs font-medium">{item.title}</div><div className="mt-1 text-[10px] text-muted-foreground">{project?.name ?? "Project"} · {humanize(item.status)}</div></div><PriorityMarks priority={item.priority} /><ArrowUpRight className="h-3.5 w-3.5 text-muted-foreground opacity-0 group-hover:opacity-100" /></Link>; })}</div>}</section>

			<div className="space-y-6">
				<section className="rounded-2xl border border-border bg-card text-left shadow-sm"><header className="flex items-center justify-between border-b border-border px-5 py-4"><div><h2 className="text-sm font-semibold">Attention radar</h2><p className="mt-0.5 text-[10px] text-muted-foreground">Risks, blockers, and overdue work</p></div><Ban className="h-4 w-4 text-rose-500" /></header>{attention.length === 0 ? <div className="flex items-center gap-2 px-5 py-7 text-xs text-muted-foreground"><CheckCircle2 className="h-4 w-4 text-emerald-500" /> No active warnings.</div> : <div className="divide-y divide-border">{attention.map(({ item, project }) => <Link key={item.id} to={`/projects/${project.slug}`} className="flex gap-3 px-5 py-3 hover:bg-muted/40"><KindIcon kind={item.kind} className="mt-0.5 h-3.5 w-3.5 text-rose-500" /><div className="min-w-0"><div className="truncate text-xs font-medium">{item.title}</div><div className="mt-0.5 text-[10px] text-muted-foreground">{project.name}</div></div></Link>)}</div>}</section>
				<section className="rounded-2xl border border-border bg-[#0a1020] p-5 text-left text-slate-100 shadow-sm"><div className="flex items-center justify-between"><div><div className="font-mono text-[10px] uppercase tracking-[0.18em] text-cyan-300">Index telemetry</div><div className="mt-2 text-sm font-semibold">{data.lastIndexRun?.status ?? "Awaiting first run"}</div></div><Activity className="h-5 w-5 text-cyan-300" /></div><div className="mt-5 grid grid-cols-3 gap-3">{[["Notes", data.lastIndexRun?.documentsSeen ?? 0], ["Repos", data.lastIndexRun?.repositoriesSeen ?? 0], ["Changed", data.lastIndexRun?.evidenceChanged ?? 0]].map(([label, value]) => <div key={label} className="rounded-lg border border-white/10 bg-white/5 p-3"><div className="font-mono text-lg">{value}</div><div className="mt-0.5 text-[9px] uppercase tracking-wider text-slate-400">{label}</div></div>)}</div><div className="mt-4 flex items-center gap-2 text-[10px] text-slate-400"><Clock3 className="h-3 w-3" /> {data.lastIndexRun ? `${data.lastIndexRun.trigger} · ${formatRelative(data.lastIndexRun.finishedAt)}` : "Startup indexing is automatic"}</div></section>
			</div>
		</div>
		</div>
	);
}
