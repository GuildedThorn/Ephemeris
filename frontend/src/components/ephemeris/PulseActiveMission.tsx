import { useEffect, useMemo, useState } from "react";
import { Link } from "react-router-dom";
import ReactMarkdown from "react-markdown";
import remarkGfm from "remark-gfm";
import {
	Ban,
	BookOpen,
	CheckCircle2,
	Clipboard,
	Clock3,
	ExternalLink,
	FileDiff,
	Flag,
	LoaderCircle,
	Pause,
	Play,
	Radio,
	Send,
	Sparkles,
	Square,
	TimerReset,
} from "lucide-react";
import {
	abandonPulse,
	completePulse,
	logPulse,
	pausePulse,
	resumePulse,
} from "@backend/api";
import type {
	PulseCompletionResult,
	PulseEntryKind,
	PulseOutcome,
	PulseSessionDetail,
} from "@backend/types";
import { Button } from "@components/ui/Button";
import { Input } from "@components/ui/Input";
import { Textarea } from "@components/ui/TextArea";
import { KindIcon, ProgressBar, formatRelative, humanize } from "@components/ephemeris/Primitives";
import { cn } from "@lib/utils";

const entryKinds: { value: Exclude<PulseEntryKind, "system">; label: string }[] = [
	{ value: "progress", label: "Progress" },
	{ value: "evidence", label: "Evidence" },
	{ value: "blocker", label: "Blocker" },
	{ value: "decision", label: "Decision" },
	{ value: "note", label: "Note" },
];

const outcomes: { value: Exclude<PulseOutcome, "abandoned">; label: string; hint: string }[] = [
	{ value: "completed", label: "Completed", hint: "The planned slice landed" },
	{ value: "partial", label: "Partial", hint: "Meaningful progress, more remains" },
	{ value: "blocked", label: "Blocked", hint: "A concrete obstacle stopped work" },
	{ value: "pivoted", label: "Pivoted", hint: "Evidence changed the right next move" },
];

function clock(milliseconds: number) {
	const absolute = Math.abs(Math.floor(milliseconds / 1000));
	const hours = Math.floor(absolute / 3600);
	const minutes = Math.floor((absolute % 3600) / 60);
	const seconds = absolute % 60;
	return `${milliseconds < 0 ? "+" : ""}${hours ? `${String(hours).padStart(2, "0")}:` : ""}${String(minutes).padStart(2, "0")}:${String(seconds).padStart(2, "0")}`;
}

export function PulseActiveMission({
	detail,
	onRefresh,
	onCompleted,
}: {
	detail: PulseSessionDetail;
	onRefresh: () => Promise<void> | void;
	onCompleted: (result: PulseCompletionResult) => void;
}) {
	const { session, project, workItem, entries } = detail;
	const [now, setNow] = useState(() => new Date(session.startedAt).getTime());
	const [kind, setKind] = useState<Exclude<PulseEntryKind, "system">>("progress");
	const [content, setContent] = useState("");
	const [evidenceUri, setEvidenceUri] = useState("");
	const [busy, setBusy] = useState<string | null>(null);
	const [error, setError] = useState<string | null>(null);
	const [closing, setClosing] = useState(false);
	const [outcome, setOutcome] = useState<Exclude<PulseOutcome, "abandoned">>("partial");
	const [summary, setSummary] = useState("");
	const [confirmComplete, setConfirmComplete] = useState(false);
	const [reconcile, setReconcile] = useState(true);
	const [writeLog, setWriteLog] = useState(true);
	const [showAbandon, setShowAbandon] = useState(false);
	const [abandonReason, setAbandonReason] = useState("");
	const [copied, setCopied] = useState(false);

	useEffect(() => {
		const timer = window.setInterval(() => setNow(Date.now()), 1000);
		return () => window.clearInterval(timer);
	}, []);
	const started = new Date(session.startedAt).getTime();
	const isPaused = session.status === "paused";
	const effectiveNow = isPaused && session.pausedAt ? new Date(session.pausedAt).getTime() : now;
	const elapsed = Math.max(0, effectiveNow - started - session.pausedSeconds * 1000);
	const planned = Math.max(1, session.plannedMinutes * 60_000);
	const progress = Math.min(100, Math.round((elapsed / planned) * 100));
	const remaining = planned - elapsed;
	const meaningfulEntries = useMemo(() => entries.filter((entry) => entry.kind !== "system"), [entries]);

	const perform = async (name: string, operation: () => Promise<unknown>) => {
		setBusy(name);
		setError(null);
		try {
			await operation();
			await onRefresh();
		} catch (reason) {
			setError(reason instanceof Error ? reason.message : "Pulse could not complete that action.");
		} finally {
			setBusy(null);
		}
	};

	const submitEntry = async (event: React.FormEvent) => {
		event.preventDefault();
		if (!content.trim()) return;
		await perform("log", async () => {
			await logPulse(session.id, {
				kind,
				content: content.trim(),
				evidenceUri: evidenceUri.trim() || undefined,
				affectTaskStatus: kind === "blocker",
			});
			setContent("");
			setEvidenceUri("");
		});
	};

	const finish = async (event: React.FormEvent) => {
		event.preventDefault();
		if (!summary.trim()) return;
		setBusy("complete");
		setError(null);
		try {
			const result = await completePulse(session.id, {
				outcome,
				summary: summary.trim(),
				confirmTaskComplete: outcome === "completed" && confirmComplete,
				generateReconciliation: reconcile,
				generateLogProposal: writeLog,
			});
			onCompleted(result);
			await onRefresh();
		} catch (reason) {
			setError(reason instanceof Error ? reason.message : "Pulse could not close the mission.");
		} finally {
			setBusy(null);
		}
	};

	const abandon = async (event: React.FormEvent) => {
		event.preventDefault();
		if (!abandonReason.trim()) return;
		await perform("abandon", async () => {
			await abandonPulse(session.id, abandonReason.trim());
			setShowAbandon(false);
		});
	};

	const copyContext = async () => {
		try {
			await navigator.clipboard.writeText(session.contextMarkdown);
			setCopied(true);
			window.setTimeout(() => setCopied(false), 1800);
		} catch (reason) {
			setError(reason instanceof Error ? reason.message : "Could not copy the context package.");
		}
	};

	return (
		<section className="overflow-hidden rounded-3xl border border-cyan-400/25 bg-[#080d1b] text-left text-slate-100 shadow-[0_30px_100px_rgb(2_8_23_/_0.35)]">
			<div className="relative overflow-hidden border-b border-white/10 p-5 sm:p-7">
				<div className="pointer-events-none absolute -right-24 -top-40 h-80 w-80 rounded-full bg-cyan-400/10 blur-3xl" />
				<div className="relative flex flex-col gap-6 lg:flex-row lg:items-start lg:justify-between">
					<div className="min-w-0">
						<div className="flex flex-wrap items-center gap-2 font-mono text-[10px] uppercase tracking-[0.17em] text-cyan-300"><span className="inline-flex items-center gap-2"><Radio className={cn("h-3.5 w-3.5", !isPaused && "animate-pulse")} />{isPaused ? "Mission paused" : "Pulse live"}</span><span className="text-slate-600">/</span><span>{project.name}</span><span className="text-slate-600">/</span><span>{humanize(session.mode)}</span></div>
						<div className="mt-4 flex items-start gap-3">{workItem && <div className="rounded-xl border border-white/10 bg-white/5 p-2.5 text-cyan-300"><KindIcon kind={workItem.kind} className="h-5 w-5" /></div>}<div><h1 className="max-w-3xl text-2xl font-semibold tracking-[-0.04em] sm:text-3xl">{session.title}</h1><p className="mt-2 max-w-3xl text-sm leading-6 text-slate-400">{session.objective}</p></div></div>
					</div>
					<div className="shrink-0 rounded-2xl border border-white/10 bg-black/20 px-5 py-4 text-right">
						<div className={cn("font-mono text-4xl font-semibold tracking-[-0.05em]", remaining < 0 ? "text-amber-300" : "text-cyan-200")}>{isPaused ? "PAUSED" : clock(remaining)}</div>
						<div className="mt-1 text-[9px] uppercase tracking-[0.18em] text-slate-500">{remaining < 0 ? "Over planned window" : "Remaining"}</div>
					</div>
				</div>
				<div className="relative mt-6"><div className="mb-2 flex items-center justify-between font-mono text-[10px] text-slate-400"><span>{Math.round(elapsed / 60000)}m elapsed</span><span>{session.plannedMinutes}m flight plan</span></div><ProgressBar value={progress} className="bg-white/10" /></div>
				<div className="relative mt-5 flex flex-wrap gap-2">
					<Button variant="outline" size="sm" className="border-white/15 bg-white/5 text-slate-200 hover:bg-white/10 hover:text-white" onClick={() => void perform(isPaused ? "resume" : "pause", () => isPaused ? resumePulse(session.id) : pausePulse(session.id))} disabled={busy !== null}>{busy === "pause" || busy === "resume" ? <LoaderCircle className="h-3.5 w-3.5 animate-spin" /> : isPaused ? <Play className="h-3.5 w-3.5" /> : <Pause className="h-3.5 w-3.5" />}{isPaused ? "Resume" : "Pause"}</Button>
					<Button variant="outline" size="sm" className="border-white/15 bg-white/5 text-slate-200 hover:bg-white/10 hover:text-white" onClick={() => void copyContext()}><Clipboard className="h-3.5 w-3.5" />{copied ? "Copied" : "Copy agent package"}</Button>
					<Button size="sm" className="bg-cyan-300 text-slate-950 hover:bg-cyan-200 hover:text-slate-950" onClick={() => setClosing((value) => !value)}><Flag className="h-3.5 w-3.5" />Close the loop</Button>
					<Button variant="ghost" size="sm" className="text-slate-500 hover:bg-rose-400/10 hover:text-rose-300" onClick={() => setShowAbandon((value) => !value)}><Square className="h-3.5 w-3.5" />Abandon</Button>
				</div>
				{error && <div className="relative mt-4 rounded-xl border border-rose-400/20 bg-rose-400/10 px-4 py-3 text-xs text-rose-200">{error}</div>}
			</div>

			{closing && (
				<form onSubmit={finish} className="border-b border-white/10 bg-cyan-300/[0.04] p-5 sm:p-7">
					<div className="flex items-center gap-3"><div className="rounded-xl bg-cyan-300/10 p-2 text-cyan-300"><CheckCircle2 className="h-5 w-5" /></div><div><h2 className="font-semibold">Close the execution loop</h2><p className="text-xs text-slate-400">Your report remains a claim until reconcile finds supporting evidence.</p></div></div>
					<div className="mt-5 grid gap-2 sm:grid-cols-4">{outcomes.map((item) => <button key={item.value} type="button" onClick={() => { setOutcome(item.value); if (item.value !== "completed") setConfirmComplete(false); }} className={cn("rounded-xl border p-3 text-left", outcome === item.value ? "border-cyan-300/50 bg-cyan-300/10" : "border-white/10 bg-white/[0.03]")}><div className="text-xs font-semibold">{item.label}</div><div className="mt-1 text-[10px] leading-4 text-slate-500">{item.hint}</div></button>)}</div>
					<Textarea value={summary} onChange={(event) => setSummary(event.target.value)} rows={4} required className="mt-4 resize-none border-white/10 bg-black/20 text-slate-100" placeholder="What changed, what evidence exists, and what remains?" />
					<div className="mt-4 grid gap-2 text-xs sm:grid-cols-3">
						<label className={cn("flex items-start gap-2 rounded-xl border p-3", outcome === "completed" ? "border-white/10" : "border-white/5 opacity-40")}><input type="checkbox" checked={confirmComplete} onChange={(event) => setConfirmComplete(event.target.checked)} disabled={outcome !== "completed"} className="mt-0.5 accent-cyan-300" /><span><strong className="block text-[11px]">Mark task done</strong><span className="text-[10px] text-slate-500">Explicit completion claim</span></span></label>
						<label className="flex items-start gap-2 rounded-xl border border-white/10 p-3"><input type="checkbox" checked={reconcile} onChange={(event) => setReconcile(event.target.checked)} className="mt-0.5 accent-cyan-300" /><span><strong className="block text-[11px]">Reconcile evidence</strong><span className="text-[10px] text-slate-500">Propose plan corrections</span></span></label>
						<label className="flex items-start gap-2 rounded-xl border border-white/10 p-3"><input type="checkbox" checked={writeLog} onChange={(event) => setWriteLog(event.target.checked)} className="mt-0.5 accent-cyan-300" /><span><strong className="block text-[11px]">Propose flight log</strong><span className="text-[10px] text-slate-500">Approval required</span></span></label>
					</div>
					<div className="mt-5 flex justify-end gap-2"><Button type="button" variant="ghost" size="sm" className="text-slate-400" onClick={() => setClosing(false)}>Cancel</Button><Button type="submit" size="sm" className="bg-cyan-300 text-slate-950 hover:bg-cyan-200 hover:text-slate-950" disabled={busy !== null || !summary.trim()}>{busy === "complete" ? <LoaderCircle className="h-3.5 w-3.5 animate-spin" /> : <Sparkles className="h-3.5 w-3.5" />}{busy === "complete" ? "Reconciling…" : "Complete mission"}</Button></div>
				</form>
			)}

			{showAbandon && (
				<form onSubmit={abandon} className="border-b border-rose-400/15 bg-rose-400/[0.04] p-5 sm:px-7">
					<div className="flex gap-3"><Ban className="mt-1 h-4 w-4 text-rose-300" /><div className="flex-1"><div className="text-sm font-semibold">Abandon, but remember why</div><p className="mt-1 text-xs text-slate-500">The mission stays in project history; its task status is not silently changed.</p><div className="mt-3 flex gap-2"><Input value={abandonReason} onChange={(event) => setAbandonReason(event.target.value)} required className="border-white/10 bg-black/20 text-slate-100" placeholder="Why are you stopping?" /><Button type="submit" variant="destructive" size="sm" disabled={busy !== null || !abandonReason.trim()}>{busy === "abandon" ? <LoaderCircle className="h-3.5 w-3.5 animate-spin" /> : "Abandon"}</Button></div></div></div>
				</form>
			)}

			<div className="grid lg:grid-cols-[1.05fr_0.95fr]">
				<div className="border-b border-white/10 p-5 sm:p-7 lg:border-b-0 lg:border-r">
					<div className="flex items-center justify-between"><div><div className="font-mono text-[10px] uppercase tracking-[0.16em] text-cyan-300">Flight recorder</div><div className="mt-1 text-xs text-slate-500">{meaningfulEntries.length} human signal(s) · {entries.length} total events</div></div><TimerReset className="h-4 w-4 text-slate-500" /></div>
					<div className="mt-5 max-h-80 space-y-1 overflow-y-auto pr-2">{entries.map((entry) => <div key={entry.id} className={cn("flex gap-3 rounded-xl px-3 py-2.5", entry.kind === "system" ? "opacity-55" : "bg-white/[0.025]")}><span className={cn("mt-1 h-2 w-2 shrink-0 rounded-full", entry.kind === "blocker" ? "bg-rose-400" : entry.kind === "evidence" ? "bg-emerald-400" : entry.kind === "decision" ? "bg-amber-300" : entry.kind === "system" ? "bg-slate-600" : "bg-cyan-300")} /><div className="min-w-0 flex-1"><div className="flex items-center justify-between gap-2"><span className="font-mono text-[9px] uppercase tracking-wider text-slate-500">{entry.kind}</span><span className="text-[9px] text-slate-600">{formatRelative(entry.createdAt)}</span></div><p className="mt-1 whitespace-pre-wrap text-xs leading-5 text-slate-300">{entry.content}</p>{entry.evidenceUri && <a href={entry.evidenceUri} target="_blank" rel="noreferrer" className="mt-1 inline-flex items-center gap-1 font-mono text-[9px] text-cyan-300"><ExternalLink className="h-2.5 w-2.5" />evidence</a>}</div></div>)}</div>
					<form onSubmit={submitEntry} className="mt-5 rounded-2xl border border-white/10 bg-white/[0.025] p-3">
						<div className="flex flex-wrap gap-1.5">{entryKinds.map((item) => <button key={item.value} type="button" onClick={() => setKind(item.value)} className={cn("rounded-lg px-2.5 py-1.5 text-[10px] font-semibold", kind === item.value ? "bg-cyan-300 text-slate-950" : "bg-white/5 text-slate-400 hover:text-white")}>{item.label}</button>)}</div>
						<Textarea value={content} onChange={(event) => setContent(event.target.value)} rows={3} required className="mt-3 resize-none border-white/10 bg-black/20 text-slate-100" placeholder={kind === "evidence" ? "What did the evidence confirm?" : kind === "blocker" ? "What stopped progress?" : "Record what changed…"} />
						<div className="mt-2 flex gap-2"><Input value={evidenceUri} onChange={(event) => setEvidenceUri(event.target.value)} className="border-white/10 bg-black/20 text-slate-100" placeholder="Evidence URI (optional)" /><Button type="submit" size="icon" className="h-10 w-10 shrink-0 bg-cyan-300 text-slate-950 hover:bg-cyan-200" disabled={busy !== null || !content.trim()} aria-label="Record Pulse entry">{busy === "log" ? <LoaderCircle className="h-4 w-4 animate-spin" /> : <Send className="h-4 w-4" />}</Button></div>
					</form>
				</div>

				<div className="p-5 sm:p-7">
					<div className="flex items-center justify-between"><div><div className="font-mono text-[10px] uppercase tracking-[0.16em] text-cyan-300">Agent launch package</div><div className="mt-1 text-xs text-slate-500">Generated from the selected task and its strongest evidence</div></div><BookOpen className="h-4 w-4 text-slate-500" /></div>
					<div className="prose prose-sm prose-invert mt-5 max-h-[34rem] max-w-none overflow-y-auto rounded-2xl border border-white/10 bg-black/20 p-5 prose-headings:tracking-tight prose-a:text-cyan-300 prose-code:text-cyan-200"><ReactMarkdown remarkPlugins={[remarkGfm]}>{session.contextMarkdown}</ReactMarkdown></div>
					<div className="mt-4 flex flex-wrap gap-2 text-[10px] text-slate-500"><span className="rounded-lg border border-white/10 px-2 py-1">score {session.recommendationScore}</span><span className="rounded-lg border border-white/10 px-2 py-1">{humanize(session.energy)} energy</span><span className="rounded-lg border border-white/10 px-2 py-1"><Clock3 className="mr-1 inline h-3 w-3" />started {formatRelative(session.startedAt)}</span>{session.contextAgentRunId && <span className="rounded-lg border border-white/10 px-2 py-1">run {session.contextAgentRunId.slice(0, 8)}</span>}</div>
					{workItem && <Link to={`/projects/${project.slug}`} className="mt-4 inline-flex items-center gap-2 text-xs font-semibold text-cyan-300">Open project system <ExternalLink className="h-3.5 w-3.5" /></Link>}
				</div>
			</div>
		</section>
	);
}

export function PulseCompletionBanner({ result, onDismiss }: { result: PulseCompletionResult; onDismiss: () => void }) {
	return (
		<div className="rounded-2xl border border-emerald-500/25 bg-emerald-500/5 p-5 text-left">
			<div className="flex items-start justify-between gap-4"><div className="flex gap-3"><div className="rounded-xl bg-emerald-500/10 p-2 text-emerald-500"><CheckCircle2 className="h-5 w-5" /></div><div><h2 className="font-semibold">Pulse loop closed</h2><p className="mt-1 text-sm text-muted-foreground">{result.session.session.closingSummary}</p><div className="mt-3 flex flex-wrap gap-2">{result.reconciliation?.proposal && <Link to="/proposals" className="inline-flex items-center gap-1.5 rounded-lg border border-border bg-card px-3 py-2 text-xs font-semibold"><FileDiff className="h-3.5 w-3.5 text-primary" />Review reconcile proposal</Link>}{result.logProposal && <Link to="/proposals" className="inline-flex items-center gap-1.5 rounded-lg border border-border bg-card px-3 py-2 text-xs font-semibold"><BookOpen className="h-3.5 w-3.5 text-primary" />Review Pulse Log</Link>}{!result.reconciliation?.proposal && !result.logProposal && <span className="text-xs text-muted-foreground">No write-back proposals requested.</span>}</div></div></div><button type="button" onClick={onDismiss} className="text-xs text-muted-foreground hover:text-foreground">Dismiss</button></div>
		</div>
	);
}
