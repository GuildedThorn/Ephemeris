import { useCallback, useEffect, useState } from "react";
import { Link } from "react-router-dom";
import {
	Activity,
	BatteryLow,
	BrainCircuit,
	CheckCircle2,
	Clock3,
	Flame,
	Gauge,
	History,
	Layers3,
	LoaderCircle,
	Orbit,
	Rocket,
	Sparkles,
	Target,
	TimerReset,
	Zap,
} from "lucide-react";
import { getPulse, listProjects, planPulse, startPulse } from "@backend/api";
import type {
	ProjectSummary,
	PulseCompletionResult,
	PulseDashboardSnapshot,
	PulseEnergy,
	PulseMode,
	PulsePlanRecord,
} from "@backend/types";
import { Button } from "@components/ui/Button";
import Slider from "@components/ui/Slider";
import { Textarea } from "@components/ui/TextArea";
import {
	ErrorState,
	LiveIndicator,
	LoadingState,
	PageHeading,
	formatRelative,
	humanize,
} from "@components/ephemeris/Primitives";
import { PulseRecommendationCard } from "@components/ephemeris/PulseRecommendationCard";
import { PulseActiveMission, PulseCompletionBanner } from "@components/ephemeris/PulseActiveMission";
import { useEphemerisLive } from "@lib/useEphemerisLive";
import { cn } from "@lib/utils";

const energies: { value: PulseEnergy; label: string; hint: string; icon: typeof BatteryLow }[] = [
	{ value: "low", label: "Low", hint: "Protect momentum", icon: BatteryLow },
	{ value: "medium", label: "Medium", hint: "Steady execution", icon: Gauge },
	{ value: "high", label: "High", hint: "Use the sharp edge", icon: Zap },
];

const modes: { value: PulseMode; label: string; hint: string; icon: typeof Target }[] = [
	{ value: "balanced", label: "Balanced", hint: "Best total signal", icon: Target },
	{ value: "quickWins", label: "Quick wins", hint: "Close small loops", icon: Zap },
	{ value: "deepWork", label: "Deep work", hint: "Architecture and implementation", icon: BrainCircuit },
	{ value: "unblock", label: "Unblock", hint: "Clear dependency paths", icon: Layers3 },
	{ value: "ship", label: "Ship", hint: "Finish near-done work", icon: Rocket },
];

export default function Pulse() {
	const [snapshot, setSnapshot] = useState<PulseDashboardSnapshot | null>(null);
	const [projects, setProjects] = useState<ProjectSummary[]>([]);
	const [plan, setPlan] = useState<PulsePlanRecord | null>(null);
	const [minutes, setMinutes] = useState(90);
	const [energy, setEnergy] = useState<PulseEnergy>("medium");
	const [mode, setMode] = useState<PulseMode>("balanced");
	const [direction, setDirection] = useState("");
	const [project, setProject] = useState("");
	const [planning, setPlanning] = useState(false);
	const [starting, setStarting] = useState<string | null>(null);
	const [error, setError] = useState<string | null>(null);
	const [completion, setCompletion] = useState<PulseCompletionResult | null>(null);

	const load = useCallback(async () => {
		try {
			const [pulse, projectList] = await Promise.all([getPulse(), listProjects()]);
			setSnapshot(pulse);
			setProjects(projectList);
			setPlan(pulse.lastPlan ?? null);
			setError(null);
		} catch (reason) {
			setError(reason instanceof Error ? reason.message : "Could not load Pulse.");
		}
	}, []);
	useEffect(() => {
		const timer = window.setTimeout(() => void load(), 0);
		return () => window.clearTimeout(timer);
	}, [load]);
	const { live } = useEphemerisLive(load);

	const calculate = async (event: React.FormEvent) => {
		event.preventDefault();
		setPlanning(true);
		setError(null);
		try {
			const result = await planPulse({
				availableMinutes: minutes,
				energy,
				mode,
				direction: direction.trim() || undefined,
				project: project || undefined,
			});
			setPlan(result);
			await load();
		} catch (reason) {
			setError(reason instanceof Error ? reason.message : "Pulse could not calculate tonight's work.");
		} finally {
			setPlanning(false);
		}
	};

	const launch = async (recommendationId: string) => {
		if (!plan) return;
		setStarting(recommendationId);
		setError(null);
		try {
			await startPulse(plan.id, recommendationId);
			setCompletion(null);
			await load();
			window.scrollTo({ top: 0, behavior: "smooth" });
		} catch (reason) {
			setError(reason instanceof Error ? reason.message : "Pulse could not launch the mission.");
		} finally {
			setStarting(null);
		}
	};

	if (error && !snapshot) return <ErrorState message={error} retry={() => void load()} />;
	if (!snapshot) return <LoadingState label="Reading portfolio pulse…" />;
	const active = snapshot.activeSession;

	return (
		<div className="page space-y-8">
			<PageHeading
				eyebrow="Daily execution loop"
				title="Pulse"
				description="Tell Ephemeris what you have tonight. It will choose the highest-leverage coherent slice, prepare the handoff, remember the flight, and reconcile the result."
				actions={<LiveIndicator live={live} />}
			/>

			{error && <div className="rounded-xl border border-destructive/20 bg-destructive/10 px-4 py-3 text-sm text-destructive">{error}</div>}
			{completion && <PulseCompletionBanner result={completion} onDismiss={() => setCompletion(null)} />}

			<section className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
				{[
					{ label: "Focus today", value: `${snapshot.focusMinutesToday}m`, detail: `${snapshot.completedToday} loop${snapshot.completedToday === 1 ? "" : "s"} closed`, icon: Clock3 },
					{ label: "Current streak", value: snapshot.streakDays, detail: snapshot.streakDays ? "Execution days" : "Start tonight", icon: Flame },
					{ label: "Check-ins", value: snapshot.sessionsToday, detail: "Missions started today", icon: Activity },
					{ label: "Flight state", value: active ? humanize(active.session.status) : "Ready", detail: active ? active.project.name : "Awaiting capacity", icon: Orbit },
				].map(({ label, value, detail, icon: Icon }) => <div key={label} className="rounded-2xl border border-border bg-card p-4 text-left shadow-sm"><div className="flex items-center justify-between"><span className="eyebrow">{label}</span><Icon className="h-4 w-4 text-primary" /></div><div className="mt-3 font-mono text-2xl font-semibold tracking-tight">{value}</div><div className="mt-1 text-[10px] text-muted-foreground">{detail}</div></div>)}
			</section>

			{active ? (
				<PulseActiveMission detail={active} onRefresh={load} onCompleted={setCompletion} />
			) : (
				<>
					<div className="grid gap-6 xl:grid-cols-[1.08fr_0.92fr]">
						<form onSubmit={calculate} className="overflow-hidden rounded-3xl border border-border bg-card text-left shadow-sm">
							<header className="border-b border-border bg-gradient-to-r from-primary/[0.08] to-cyan-400/[0.05] p-5 sm:p-7"><div className="flex items-center gap-3"><div className="rounded-2xl bg-primary/10 p-3 text-primary"><TimerReset className="h-5 w-5" /></div><div><h2 className="text-lg font-semibold tracking-tight">Set tonight's envelope</h2><p className="mt-1 text-xs text-muted-foreground">Capacity is a constraint, not a challenge to overfill.</p></div></div></header>
							<div className="space-y-7 p-5 sm:p-7">
								<div>
									<div className="mb-4 flex items-end justify-between"><div><label className="field-label">Available time</label><p className="text-[11px] text-muted-foreground">Choose the real stop time.</p></div><div className="font-mono text-3xl font-semibold text-primary">{minutes}<span className="ml-1 text-sm text-muted-foreground">min</span></div></div>
									<Slider value={[minutes]} min={15} max={240} step={15} onValueChange={([value]) => setMinutes(value)} />
									<div className="mt-3 flex justify-between font-mono text-[9px] text-muted-foreground"><span>15m</span><span>1h</span><span>2h</span><span>3h</span><span>4h</span></div>
								</div>
								<div><label className="field-label">Energy, honestly</label><div className="grid gap-2 sm:grid-cols-3">{energies.map((item) => <button key={item.value} type="button" onClick={() => setEnergy(item.value)} className={cn("rounded-xl border p-3 text-left", energy === item.value ? "border-primary bg-primary/10" : "border-border hover:border-primary/30")}><item.icon className={cn("h-4 w-4", energy === item.value ? "text-primary" : "text-muted-foreground")} /><div className="mt-2 text-xs font-semibold">{item.label}</div><div className="mt-0.5 text-[10px] text-muted-foreground">{item.hint}</div></button>)}</div></div>
								<div><label className="field-label">Execution posture</label><div className="grid gap-2 sm:grid-cols-5">{modes.map((item) => <button key={item.value} type="button" onClick={() => setMode(item.value)} className={cn("rounded-xl border p-3 text-left", mode === item.value ? "border-primary bg-primary/10" : "border-border hover:border-primary/30")}><item.icon className={cn("h-4 w-4", mode === item.value ? "text-primary" : "text-muted-foreground")} /><div className="mt-2 text-[11px] font-semibold">{item.label}</div><div className="mt-1 hidden text-[9px] leading-4 text-muted-foreground lg:block">{item.hint}</div></button>)}</div></div>
								<div className="grid gap-4 sm:grid-cols-2"><div><label className="field-label" htmlFor="pulse-project">Project scope</label><select id="pulse-project" value={project} onChange={(event) => setProject(event.target.value)} className="h-10 w-full rounded-lg border border-input bg-background px-3 text-sm outline-none focus:border-primary"><option value="">Entire portfolio</option>{projects.map((item) => <option key={item.project.id} value={item.project.slug}>{item.project.name}</option>)}</select></div><div><label className="field-label" htmlFor="pulse-direction">What would feel meaningful?</label><Textarea id="pulse-direction" value={direction} onChange={(event) => setDirection(event.target.value)} rows={2} className="resize-none" placeholder="Optional intent, deadline, or constraint…" /></div></div>
								<Button type="submit" size="lg" className="w-full" disabled={planning}>{planning ? <LoaderCircle className="h-4 w-4 animate-spin" /> : <Sparkles className="h-4 w-4" />}{planning ? "Calculating from evidence…" : "Calculate tonight's Pulse"}</Button>
							</div>
						</form>

						<aside className="relative overflow-hidden rounded-3xl border border-white/10 bg-[#080d1b] p-6 text-left text-slate-100 shadow-sm sm:p-8">
							<div className="pointer-events-none absolute -right-16 -top-20 h-64 w-64 rounded-full bg-indigo-500/20 blur-3xl" />
							<div className="relative"><div className="font-mono text-[10px] uppercase tracking-[0.18em] text-cyan-300">Selection doctrine</div><h2 className="mt-4 text-2xl font-semibold tracking-[-0.04em]">Leverage that fits reality.</h2><p className="mt-3 text-sm leading-6 text-slate-400">Pulse scores executable work, not aspiration. It combines priority, dependency impact, urgency, momentum, evidence quality, and how honestly the work fits your time and energy.</p>
								<div className="mt-7 space-y-4">{[
									["01", "No hidden completion", "Reports are reconciled against commits and tests."],
									["02", "No infinite sessions", "Every mission has a planned stop and coherent slice."],
									["03", "No memory loss", "Context, logs, outcomes, and rejected proposals remain durable."],
								].map(([number, title, copy]) => <div key={number} className="flex gap-4 border-t border-white/10 pt-4"><span className="font-mono text-[10px] text-cyan-300">{number}</span><div><div className="text-xs font-semibold">{title}</div><div className="mt-1 text-[11px] leading-5 text-slate-500">{copy}</div></div></div>)}</div>
								<div className="mt-8 rounded-2xl border border-cyan-300/15 bg-cyan-300/[0.05] p-4"><div className="flex items-center gap-2 text-xs font-semibold text-cyan-200"><CheckCircle2 className="h-4 w-4" />Changes still require consent</div><p className="mt-2 text-[11px] leading-5 text-slate-500">Starting a mission can mark its selected task in progress. Markdown reconciliation and flight logs remain proposals until you approve their exact diffs.</p></div>
							</div>
						</aside>
					</div>

					{plan && (
						<section className="space-y-4">
							<div className="flex flex-col gap-3 text-left sm:flex-row sm:items-end sm:justify-between"><div><div className="eyebrow text-primary">Calculated trajectory</div><h2 className="mt-1 text-2xl font-semibold tracking-tight">Tonight's ranked missions</h2><p className="mt-1 text-xs text-muted-foreground">{plan.candidateCount} candidates considered · {plan.excludedCount} excluded · generated {formatRelative(plan.generatedAt)}</p></div><div className="rounded-xl border border-border bg-card px-4 py-2 font-mono text-[10px] text-muted-foreground">{plan.availableMinutes}m / {humanize(plan.energy)} / {humanize(plan.mode)}</div></div>
							{plan.recommendations.length === 0 ? <div className="rounded-2xl border border-dashed border-border p-10 text-center"><Target className="mx-auto h-6 w-6 text-primary" /><h3 className="mt-3 font-semibold">No executable trajectory</h3><p className="mt-1 text-sm text-muted-foreground">Broaden the project scope or run a fresh index.</p></div> : <div className="grid gap-4 lg:grid-cols-2">{plan.recommendations.map((recommendation) => <PulseRecommendationCard key={recommendation.id} recommendation={recommendation} starting={starting === recommendation.id} onStart={() => void launch(recommendation.id)} />)}</div>}
						</section>
					)}
				</>
			)}

			{snapshot.recentSessions.length > 0 && (
				<section className="rounded-2xl border border-border bg-card text-left shadow-sm">
					<header className="flex items-center justify-between border-b border-border px-5 py-4"><div><h2 className="text-sm font-semibold">Recent flight history</h2><p className="mt-0.5 text-[10px] text-muted-foreground">What Ephemeris recommended, what you chose, and how it ended.</p></div><History className="h-4 w-4 text-primary" /></header>
					<div className="divide-y divide-border">{snapshot.recentSessions.slice(0, 8).map((session) => { const found = projects.find((item) => item.project.id === session.projectId)?.project; return <div key={session.id} className="flex flex-col gap-3 px-5 py-4 sm:flex-row sm:items-center"><div className={cn("grid h-9 w-9 shrink-0 place-items-center rounded-xl", session.status === "completed" ? "bg-emerald-500/10 text-emerald-500" : session.status === "abandoned" ? "bg-slate-500/10 text-slate-500" : "bg-primary/10 text-primary")}><Activity className="h-4 w-4" /></div><div className="min-w-0 flex-1"><div className="truncate text-xs font-semibold">{session.title}</div><div className="mt-1 text-[10px] text-muted-foreground">{found?.name ?? "Project"} · {humanize(session.status)}{session.outcome ? ` / ${humanize(session.outcome)}` : ""} · {formatRelative(session.startedAt)}</div></div><div className="flex items-center gap-2 font-mono text-[10px] text-muted-foreground"><span>{session.plannedMinutes}m plan</span><span className="text-border">/</span><span>score {session.recommendationScore}</span>{found && <Link to={`/projects/${found.slug}`} className="ml-2 text-primary">Project →</Link>}</div></div>; })}</div>
				</section>
			)}
		</div>
	);
}
