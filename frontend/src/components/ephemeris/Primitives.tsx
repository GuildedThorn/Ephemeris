import type { ComponentType, SVGProps } from "react";
import {
	AlertTriangle,
	Ban,
	Box,
	CheckCircle2,
	CircleDot,
	Compass,
	FileText,
	Flag,
	GitCommitHorizontal,
	GitPullRequest,
	Lightbulb,
	ListChecks,
	Milestone,
	Orbit,
	Rocket,
	ShieldAlert,
	Sparkles,
	TestTube2,
} from "lucide-react";
import { cn } from "@lib/utils";
import type { EvidenceKind, ProjectHealth, WorkItemKind, WorkItemStatus } from "@backend/types";

type Icon = ComponentType<SVGProps<SVGSVGElement>>;

const healthTone: Record<ProjectHealth, string> = {
	unknown: "bg-slate-500/10 text-slate-500 ring-slate-500/20",
	onTrack: "bg-emerald-500/10 text-emerald-600 ring-emerald-500/20 dark:text-emerald-400",
	atRisk: "bg-amber-500/10 text-amber-700 ring-amber-500/20 dark:text-amber-400",
	blocked: "bg-rose-500/10 text-rose-700 ring-rose-500/20 dark:text-rose-400",
	stale: "bg-violet-500/10 text-violet-700 ring-violet-500/20 dark:text-violet-400",
};

const statusTone: Record<WorkItemStatus, string> = {
	proposed: "bg-violet-500/10 text-violet-600",
	planned: "bg-sky-500/10 text-sky-600",
	ready: "bg-cyan-500/10 text-cyan-700 dark:text-cyan-400",
	inProgress: "bg-indigo-500/10 text-indigo-700 dark:text-indigo-400",
	blocked: "bg-rose-500/10 text-rose-700 dark:text-rose-400",
	done: "bg-emerald-500/10 text-emerald-700 dark:text-emerald-400",
	dropped: "bg-slate-500/10 text-slate-500",
};

const kindIcons: Record<WorkItemKind, Icon> = {
	goal: Compass,
	milestone: Milestone,
	task: ListChecks,
	decision: Lightbulb,
	risk: ShieldAlert,
	blocker: Ban,
	artifact: Box,
};

const evidenceIcons: Record<EvidenceKind, Icon> = {
	note: FileText,
	improvement: Sparkles,
	commit: GitCommitHorizontal,
	branch: CircleDot,
	workingTree: GitCommitHorizontal,
	issue: AlertTriangle,
	pullRequest: GitPullRequest,
	ciRun: Rocket,
	testResult: TestTube2,
	decision: Lightbulb,
	agentRun: Orbit,
	manual: FileText,
};

export const humanize = (value: string) =>
	value.replace(/([a-z0-9])([A-Z])/g, "$1 $2").replace(/[-_]/g, " ").replace(/^./, (c) => c.toUpperCase());

export function formatRelative(value?: string | null) {
	if (!value) return "No activity yet";
	const date = new Date(value);
	if (Number.isNaN(date.getTime())) return "Unknown";
	const seconds = Math.round((date.getTime() - Date.now()) / 1000);
	const formatter = new Intl.RelativeTimeFormat(undefined, { numeric: "auto" });
	const ranges: [number, Intl.RelativeTimeFormatUnit][] = [
		[60, "second"],
		[60, "minute"],
		[24, "hour"],
		[7, "day"],
		[4.345, "week"],
		[12, "month"],
		[Number.POSITIVE_INFINITY, "year"],
	];
	let duration = seconds;
	for (const [amount, unit] of ranges) {
		if (Math.abs(duration) < amount) return formatter.format(Math.round(duration), unit);
		duration /= amount;
	}
	return formatter.format(Math.round(duration), "year");
}

export function HealthBadge({ health, compact = false }: { health: ProjectHealth; compact?: boolean }) {
	return (
		<span className={cn("inline-flex items-center gap-1.5 rounded-full px-2 py-1 text-[11px] font-semibold ring-1 ring-inset", healthTone[health])}>
			<span className="h-1.5 w-1.5 rounded-full bg-current" />
			{compact ? null : humanize(health)}
		</span>
	);
}

export function StatusBadge({ status }: { status: WorkItemStatus }) {
	return <span className={cn("rounded-md px-1.5 py-0.5 text-[10px] font-semibold", statusTone[status])}>{humanize(status)}</span>;
}

export function KindIcon({ kind, className }: { kind: WorkItemKind; className?: string }) {
	const IconComponent = kindIcons[kind];
	return <IconComponent className={cn("h-4 w-4", className)} />;
}

export function EvidenceIcon({ kind, className }: { kind: EvidenceKind; className?: string }) {
	const IconComponent = evidenceIcons[kind];
	return <IconComponent className={cn("h-4 w-4", className)} />;
}

export function ProgressBar({ value, className }: { value: number; className?: string }) {
	const safe = Math.max(0, Math.min(100, value));
	return (
		<div className={cn("h-1.5 overflow-hidden rounded-full bg-muted", className)} role="progressbar" aria-valuenow={safe} aria-valuemin={0} aria-valuemax={100}>
			<div className="h-full rounded-full bg-gradient-to-r from-indigo-500 via-sky-400 to-cyan-300 transition-[width] duration-500" style={{ width: `${safe}%` }} />
		</div>
	);
}

export function PageHeading({ eyebrow, title, description, actions }: { eyebrow?: string; title: string; description?: string; actions?: React.ReactNode }) {
	return (
		<div className="flex flex-col gap-4 lg:flex-row lg:items-end lg:justify-between">
			<div className="min-w-0 text-left">
				{eyebrow && <div className="eyebrow mb-2 text-primary">{eyebrow}</div>}
				<h1 className="text-3xl font-semibold tracking-[-0.04em] sm:text-4xl">{title}</h1>
				{description && <p className="mt-2 max-w-3xl text-sm leading-6 text-muted-foreground">{description}</p>}
			</div>
			{actions && <div className="flex shrink-0 flex-wrap items-center gap-2">{actions}</div>}
		</div>
	);
}

export function EmptyState({ icon: IconComponent = Flag, title, copy, action }: { icon?: Icon; title: string; copy: string; action?: React.ReactNode }) {
	return (
		<div className="flex min-h-48 flex-col items-center justify-center rounded-2xl border border-dashed border-border bg-card/40 px-6 py-10 text-center">
			<div className="mb-4 rounded-2xl border border-border bg-background p-3 shadow-sm"><IconComponent className="h-5 w-5 text-primary" /></div>
			<h3 className="font-semibold">{title}</h3>
			<p className="mt-1 max-w-md text-sm leading-6 text-muted-foreground">{copy}</p>
			{action && <div className="mt-5">{action}</div>}
		</div>
	);
}

export function LoadingState({ label = "Calculating project state…" }: { label?: string }) {
	return (
		<div className="flex min-h-[45vh] items-center justify-center gap-3 text-sm text-muted-foreground">
			<Orbit className="h-5 w-5 animate-spin text-primary" /> {label}
		</div>
	);
}

export function ErrorState({ message, retry }: { message: string; retry?: () => void }) {
	return (
		<div className="panel mx-auto my-12 max-w-lg p-6 text-left">
			<div className="flex gap-3"><AlertTriangle className="mt-0.5 h-5 w-5 shrink-0 text-destructive" /><div><h2 className="font-semibold">Ephemeris lost the signal</h2><p className="mt-1 text-sm text-muted-foreground">{message}</p>{retry && <button type="button" onClick={retry} className="mt-4 text-sm font-semibold text-primary">Try again</button>}</div></div>
		</div>
	);
}

export function LiveIndicator({ live }: { live: boolean }) {
	return <span className="inline-flex items-center gap-2 text-xs text-muted-foreground"><span className={cn("h-1.5 w-1.5 rounded-full", live ? "bg-emerald-400 shadow-[0_0_10px_rgb(52_211_153_/_0.8)]" : "bg-slate-400")} />{live ? "Live memory" : "Reconnecting"}</span>;
}

export function PriorityMarks({ priority }: { priority: number }) {
	return <span className="inline-flex gap-0.5" aria-label={`Priority ${priority}`}>{[1, 2, 3, 4].map((mark) => <span key={mark} className={cn("h-1.5 w-1.5 rounded-full", mark <= priority ? "bg-primary" : "bg-border")} />)}</span>;
}

export const kindColor: Record<WorkItemKind, string> = {
	goal: "#818cf8",
	milestone: "#38bdf8",
	task: "#67e8f9",
	decision: "#fbbf24",
	risk: "#fb923c",
	blocker: "#fb7185",
	artifact: "#a78bfa",
};

export { CheckCircle2 };
