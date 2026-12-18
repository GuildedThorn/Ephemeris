import { useState } from "react";
import {
	AlertTriangle,
	ArrowRight,
	CheckCircle2,
	ChevronDown,
	Clock3,
	Crosshair,
	ExternalLink,
	Gauge,
	Sparkles,
} from "lucide-react";
import type { PulseRecommendation } from "@backend/types";
import { Button } from "@components/ui/Button";
import { KindIcon } from "@components/ephemeris/Primitives";
import { cn } from "@lib/utils";

const breakdownLabels: [keyof PulseRecommendation["breakdown"], string][] = [
	["leverage", "Leverage"],
	["readiness", "Ready"],
	["timeFit", "Time fit"],
	["energyFit", "Energy fit"],
	["urgency", "Urgency"],
	["momentum", "Momentum"],
	["evidenceConfidence", "Evidence"],
];

export function PulseRecommendationCard({
	recommendation,
	starting,
	onStart,
}: {
	recommendation: PulseRecommendation;
	starting: boolean;
	onStart: () => void;
}) {
	const [expanded, setExpanded] = useState(recommendation.rank === 1);
	const primary = recommendation.rank === 1;
	return (
		<article
			className={cn(
				"relative overflow-hidden rounded-2xl border bg-card text-left shadow-sm transition",
				primary
					? "border-cyan-400/40 shadow-[0_18px_60px_rgb(34_211_238_/_0.08)]"
					: "border-border hover:border-primary/30",
			)}
		>
			{primary && <div className="absolute inset-x-0 top-0 h-px bg-gradient-to-r from-transparent via-cyan-300 to-transparent" />}
			<div className="p-5 sm:p-6">
				<div className="flex items-start gap-4">
					<div className="relative grid h-16 w-16 shrink-0 place-items-center rounded-full p-1" style={{ background: `conic-gradient(rgb(34 211 238) ${recommendation.score * 3.6}deg, rgb(51 65 85 / 0.2) 0deg)` }}>
						<div className="grid h-full w-full place-items-center rounded-full bg-card"><div className="text-center"><div className="font-mono text-xl font-semibold leading-none">{recommendation.score}</div><div className="mt-1 text-[8px] uppercase tracking-wider text-muted-foreground">signal</div></div></div>
					</div>
					<div className="min-w-0 flex-1">
						<div className="flex flex-wrap items-center gap-2">
							<span className="font-mono text-[10px] font-semibold uppercase tracking-[0.16em] text-cyan-600 dark:text-cyan-300">#{recommendation.rank} · {recommendation.projectName}</span>
							{primary && <span className="rounded-full bg-cyan-400/10 px-2 py-0.5 text-[9px] font-semibold uppercase tracking-wider text-cyan-700 dark:text-cyan-300">Recommended</span>}
						</div>
						<div className="mt-2 flex items-start gap-2">
							{recommendation.workItemKind && <KindIcon kind={recommendation.workItemKind} className="mt-1 shrink-0 text-primary" />}
							<h2 className="text-lg font-semibold leading-6 tracking-tight">{recommendation.title}</h2>
						</div>
						<p className="mt-2 text-sm leading-6 text-muted-foreground">{recommendation.whyNow}</p>
					</div>
				</div>

				<div className="mt-5 grid grid-cols-3 gap-2">
					<div className="rounded-xl bg-muted/60 p-3"><Clock3 className="h-3.5 w-3.5 text-primary" /><div className="mt-2 font-mono text-sm font-semibold">~{recommendation.estimateMinutes}m</div><div className="text-[9px] uppercase tracking-wider text-muted-foreground">Estimate</div></div>
					<div className="rounded-xl bg-muted/60 p-3"><Gauge className="h-3.5 w-3.5 text-primary" /><div className="mt-2 font-mono text-sm font-semibold">{recommendation.confidence}%</div><div className="text-[9px] uppercase tracking-wider text-muted-foreground">Confidence</div></div>
					<div className="rounded-xl bg-muted/60 p-3"><Sparkles className="h-3.5 w-3.5 text-primary" /><div className="mt-2 font-mono text-sm font-semibold">{recommendation.citations.length}</div><div className="text-[9px] uppercase tracking-wider text-muted-foreground">Sources</div></div>
				</div>

				<div className="mt-5 rounded-xl border border-border bg-background/60 p-4">
					<div className="flex gap-3"><Crosshair className="mt-0.5 h-4 w-4 shrink-0 text-cyan-500" /><div><div className="text-[10px] font-semibold uppercase tracking-wider text-muted-foreground">First move</div><p className="mt-1 text-xs leading-5">{recommendation.firstStep}</p></div></div>
				</div>

				{expanded && (
					<div className="mt-5 space-y-5 border-t border-border pt-5">
						<div>
							<div className="eyebrow mb-3">Signal anatomy</div>
							<div className="grid gap-x-5 gap-y-2 sm:grid-cols-2">
								{breakdownLabels.map(([key, label]) => {
									const value = recommendation.breakdown[key];
									return <div key={key} className="grid grid-cols-[5rem_1fr_1.5rem] items-center gap-2 text-[10px]"><span className="text-muted-foreground">{label}</span><div className="h-1 overflow-hidden rounded-full bg-muted"><div className="h-full rounded-full bg-gradient-to-r from-indigo-500 to-cyan-400" style={{ width: `${Math.min(100, value * 5)}%` }} /></div><span className="text-right font-mono">{value}</span></div>;
								})}
							</div>
							{recommendation.breakdown.penalty > 0 && <div className="mt-2 text-[10px] text-rose-500">−{recommendation.breakdown.penalty} risk/dependency penalty</div>}
						</div>
						<div className="grid gap-4 sm:grid-cols-2">
							<div><div className="eyebrow mb-2">Why it ranks</div><ul className="space-y-1.5">{recommendation.reasons.map((reason) => <li key={reason} className="flex gap-2 text-xs leading-5"><CheckCircle2 className="mt-0.5 h-3.5 w-3.5 shrink-0 text-emerald-500" />{reason}</li>)}</ul></div>
							<div><div className="eyebrow mb-2">Done means</div><p className="text-xs leading-5 text-muted-foreground">{recommendation.definitionOfDone}</p></div>
						</div>
						{recommendation.warnings.length > 0 && <div className="rounded-xl border border-amber-500/20 bg-amber-500/5 p-3">{recommendation.warnings.map((warning) => <div key={warning} className="flex gap-2 text-[11px] leading-5 text-amber-700 dark:text-amber-300"><AlertTriangle className="mt-1 h-3 w-3 shrink-0" />{warning}</div>)}</div>}
						<div><div className="eyebrow mb-2">Evidence ledger</div><div className="space-y-1.5">{recommendation.citations.map((citation) => <a key={citation.key} href={citation.sourceUri} target="_blank" rel="noreferrer" className="flex items-center gap-2 rounded-lg border border-border px-3 py-2 font-mono text-[10px] text-muted-foreground hover:border-primary/30 hover:text-primary"><span className="text-primary">{citation.key}</span><span className="min-w-0 flex-1 truncate">{citation.label}</span><ExternalLink className="h-3 w-3" /></a>)}</div></div>
					</div>
				)}
			</div>
			<footer className="flex flex-wrap items-center justify-between gap-3 border-t border-border bg-muted/20 px-5 py-3 sm:px-6">
				<button type="button" onClick={() => setExpanded((value) => !value)} className="inline-flex items-center gap-1.5 text-[11px] font-semibold text-muted-foreground hover:text-foreground">{expanded ? "Hide reasoning" : "Inspect reasoning"}<ChevronDown className={cn("h-3.5 w-3.5 transition", expanded && "rotate-180")} /></button>
				<Button size="sm" onClick={onStart} disabled={starting}>{starting ? "Preparing context…" : "Launch mission"}<ArrowRight className="h-3.5 w-3.5" /></Button>
			</footer>
		</article>
	);
}
