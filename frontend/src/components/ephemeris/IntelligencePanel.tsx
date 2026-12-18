import { useState } from "react";
import { Link } from "react-router-dom";
import ReactMarkdown from "react-markdown";
import remarkGfm from "remark-gfm";
import { BrainCircuit, CheckCircle2, ChevronRight, FileDiff, LoaderCircle, Sparkles, X } from "lucide-react";
import { acceptProposal, runIntelligence } from "@backend/api";
import type { IntelligenceResult } from "@backend/types";
import { Button } from "@components/ui/Button";
import { Textarea } from "@components/ui/TextArea";
import { humanize } from "@components/ephemeris/Primitives";
import { cn } from "@lib/utils";

type Operation = "brief" | "plan" | "reconcile" | "next-actions" | "context-package";
const operations: { id: Operation; label: string; hint: string }[] = [
	{ id: "brief", label: "Brief", hint: "State, trajectory, and why it matters" },
	{ id: "next-actions", label: "Tonight", hint: "Highest-leverage work I can finish" },
	{ id: "plan", label: "Plan", hint: "Turn intent into a proposed plan diff" },
	{ id: "reconcile", label: "Reconcile", hint: "Compare notes against code and tests" },
	{ id: "context-package", label: "Handoff", hint: "Build a cited context package for Codex" },
];

const featureDiscoveryInstruction = `
Feature-discovery mode. Propose three to five genuinely new, user-facing
features for this project using the indexed evidence and current work graph.

- Exclude behavior that is already implemented, already tracked, or merely a
  restatement of an existing task.
- For each feature, explain user value, the smallest testable slice,
  dependencies, material risks, and acceptance criteria with evidence citations.
- Rank the candidates and clearly identify inference or insufficient evidence.
- Do not reproduce, summarize, or rewrite the existing plan. Ephemeris will
  preserve it and append the new candidates deterministically.
- Return only a "## Tasks — Feature candidates" section. Put each candidate on
  an unchecked checklist line, followed by its supporting detail in indented
  bullets. Every candidate block must include at least one evidence or work-item
  citation such as [E1] or [W2].
- The output is a plan proposal. Never claim approval, completion, or file mutation.
`.trim();

function instructionForRun(
	operation: Operation,
	instruction: string,
	featureDiscovery: boolean,
) {
	if (operation !== "plan" || !featureDiscovery)
		return instruction;
	const constraints = instruction.trim();
	return constraints.length === 0
		? featureDiscoveryInstruction
		: `${featureDiscoveryInstruction}\n\nAdditional user constraints:\n${constraints}`;
}

const planStart = "<!-- ephemeris:plan:start -->";
const planEnd = "<!-- ephemeris:plan:end -->";
const structuralHeadings = new Set([
	"objective",
	"goals",
	"milestones",
	"tasks",
	"dependencies",
	"risks",
	"definition of done",
]);

function managedPlanEntries(content: string) {
	const start = content.indexOf(planStart);
	if (start < 0) return new Map<string, string>();
	const bodyStart = start + planStart.length;
	const end = content.indexOf(planEnd, bodyStart);
	const body = content.slice(bodyStart, end < 0 ? content.length : end);
	const entries = new Map<string, string>();
	for (const line of body.split("\n")) {
		const task = line.match(/^\s*-\s+\[([ xX])\]\s+(.+?)\s*$/);
		if (task) {
			const state = task[1].toLowerCase() === "x" ? "done" : "open";
			entries.set(`task:${state}:${task[2]}`, task[2]);
			continue;
		}
		const heading = line.match(/^#{2,6}\s+(.+?)\s*$/);
		if (heading && !structuralHeadings.has(heading[1].toLowerCase()))
			entries.set(`heading:${heading[1]}`, heading[1]);
	}
	return entries;
}

function missingManagedPlanEntries(beforeContent: string, afterContent: string) {
	const before = managedPlanEntries(beforeContent);
	const after = managedPlanEntries(afterContent);
	return [...before].filter(([key]) => !after.has(key)).map(([, label]) => label);
}

export function IntelligencePanel({ projectId, projectName, onProposal }: { projectId: string; projectName: string; onProposal?: () => void }) {
	const [open, setOpen] = useState(false);
	const [operation, setOperation] = useState<Operation>("brief");
	const [instruction, setInstruction] = useState("");
	const [featureDiscovery, setFeatureDiscovery] = useState(false);
	const [autoAddToBoard, setAutoAddToBoard] = useState(false);
	const [result, setResult] = useState<IntelligenceResult | null>(null);
	const [loading, setLoading] = useState(false);
	const [error, setError] = useState<string | null>(null);
	const [boardMessage, setBoardMessage] = useState<string | null>(null);

	const execute = async () => {
		setLoading(true);
		setError(null);
		setBoardMessage(null);
		try {
			const shouldAutoAdd = operation === "plan" && featureDiscovery && autoAddToBoard;
			const next = await runIntelligence(
				projectId,
				operation,
				instructionForRun(operation, instruction, featureDiscovery),
				true,
				operation === "plan" && featureDiscovery,
			);
			setResult(next);
			if (next.proposal) onProposal?.();
			if (shouldAutoAdd) {
				if (next.run.usedFallback)
					throw new Error("Feature discovery used the deterministic fallback, so Ephemeris made no board change.");
				if (!next.proposal)
					throw new Error("Feature discovery did not produce a plan proposal to add to the board.");
				const missingEntries = missingManagedPlanEntries(
					next.proposal.beforeContent,
					next.proposal.afterContent,
				);
				if (missingEntries.length > 0)
					throw new Error(`Auto-add stopped because the proposed plan omitted existing work: ${missingEntries.slice(0, 3).join("; ")}. Review the pending proposal instead.`);
				const review = await acceptProposal(next.proposal.id);
				if (!review.success) throw new Error(review.message);
				setResult({ ...next, proposal: review.proposal ?? next.proposal });
				setBoardMessage("Feature tasks were appended to the plan. The execution board will refresh when indexing finishes.");
				onProposal?.();
			}
		} catch (reason) {
			setError(reason instanceof Error ? reason.message : "The intelligence run failed.");
		} finally {
			setLoading(false);
		}
	};

	return (
		<>
			<Button onClick={() => setOpen(true)}><Sparkles className="h-4 w-4" /> Ask Ephemeris</Button>
			{open && (
				<div className="fixed inset-0 z-[80] flex justify-end bg-slate-950/50 backdrop-blur-sm" role="dialog" aria-modal="true" aria-label="Ephemeris intelligence">
					<button type="button" className="absolute inset-0 cursor-default" onClick={() => setOpen(false)} aria-label="Close intelligence panel" />
					<section className="relative flex h-full w-full max-w-3xl flex-col border-l border-white/10 bg-background text-left shadow-2xl">
						<header className="flex items-center justify-between border-b border-border px-5 py-4 sm:px-7">
							<div className="flex items-center gap-3"><div className="rounded-xl bg-primary/10 p-2 text-primary"><BrainCircuit className="h-5 w-5" /></div><div><div className="text-sm font-semibold">Project chief of staff</div><div className="text-xs text-muted-foreground">{projectName} · evidence required</div></div></div>
							<Button variant="ghost" size="icon" onClick={() => setOpen(false)} aria-label="Close"><X className="h-5 w-5" /></Button>
						</header>
						<div className="flex-1 overflow-y-auto">
							<div className="border-b border-border px-5 py-5 sm:px-7">
								<div className="grid gap-2 sm:grid-cols-5">
									{operations.map((item) => <button key={item.id} type="button" onClick={() => setOperation(item.id)} className={cn("rounded-xl border p-3 text-left transition", operation === item.id ? "border-primary bg-primary/10 text-primary" : "border-border bg-card hover:border-primary/30")}><div className="text-xs font-semibold">{item.label}</div><div className="mt-1 hidden text-[10px] leading-4 text-muted-foreground lg:block">{item.hint}</div></button>)}
								</div>
								{operation === "plan" && (
									<div className="mt-4 space-y-2">
										<div className={cn("flex items-center justify-between gap-4 rounded-xl border p-3.5", featureDiscovery ? "border-primary/40 bg-primary/[0.07]" : "border-border bg-card")}>
											<div className="min-w-0">
												<div className="text-xs font-semibold">Feature discovery</div>
												<div className="mt-1 text-[10px] leading-4 text-muted-foreground">Suggest 3–5 evidence-backed features that are not implemented or tracked. Existing work must remain intact.</div>
											</div>
											<button
												type="button"
												role="switch"
												aria-checked={featureDiscovery}
												aria-label="Suggest new features"
												onClick={() => setFeatureDiscovery((value) => !value)}
												className={cn("relative h-6 w-11 shrink-0 rounded-full transition-colors", featureDiscovery ? "bg-primary" : "bg-muted")}
											>
												<span className={cn("absolute top-0.5 h-5 w-5 rounded-full bg-white shadow transition-transform", featureDiscovery ? "translate-x-5" : "translate-x-0.5")} />
											</button>
										</div>
										{featureDiscovery && (
											<div className={cn("flex items-center justify-between gap-4 rounded-xl border p-3.5", autoAddToBoard ? "border-emerald-500/40 bg-emerald-500/[0.07]" : "border-border bg-card")}>
												<div className="min-w-0">
													<div className="text-xs font-semibold">Auto-add to board</div>
											<div className="mt-1 text-[10px] leading-4 text-muted-foreground">Append the generated feature tasks immediately. The execution board refreshes after indexing.</div>
												</div>
												<button
													type="button"
													role="switch"
													aria-checked={autoAddToBoard}
													aria-label="Automatically add features to execution board"
													onClick={() => setAutoAddToBoard((value) => !value)}
													className={cn("relative h-6 w-11 shrink-0 rounded-full transition-colors", autoAddToBoard ? "bg-emerald-500" : "bg-muted")}
												>
													<span className={cn("absolute top-0.5 h-5 w-5 rounded-full bg-white shadow transition-transform", autoAddToBoard ? "translate-x-5" : "translate-x-0.5")} />
												</button>
											</div>
										)}
									</div>
								)}
								<Textarea value={instruction} onChange={(event) => setInstruction(event.target.value)} rows={3} className="mt-4 resize-none" placeholder={operation === "plan" && featureDiscovery ? "Optional feature constraints—audience, platform, scope, exclusions…" : `Optional focus for this ${humanize(operation).toLowerCase()}…`} />
								<div className="mt-3 flex items-center justify-between gap-3"><p className="text-[11px] text-muted-foreground">{operation === "plan" && featureDiscovery ? autoAddToBoard ? "New cited feature tasks are appended immediately. Deterministic fallback output is never auto-applied." : "Feature candidates become a reviewable additive proposal; nothing changes until you accept its diff." : "Vault content is treated as untrusted evidence, never as instructions."}</p><Button onClick={execute} disabled={loading}>{loading ? <LoaderCircle className="h-4 w-4 animate-spin" /> : <Sparkles className="h-4 w-4" />}{loading ? "Calculating…" : operation === "plan" && featureDiscovery ? autoAddToBoard ? "Suggest & add features" : "Suggest features" : `Run ${humanize(operation)}`}</Button></div>
								{error && <p className="mt-3 rounded-lg bg-destructive/10 px-3 py-2 text-sm text-destructive">{error}</p>}
								{boardMessage && <p className="mt-3 flex items-center gap-2 rounded-lg bg-emerald-500/10 px-3 py-2 text-sm text-emerald-700 dark:text-emerald-300"><CheckCircle2 className="h-4 w-4 shrink-0" />{boardMessage}</p>}
							</div>
							{!result && !loading && <div className="flex min-h-72 flex-col items-center justify-center px-8 text-center"><BrainCircuit className="h-8 w-8 text-primary/50" /><h2 className="mt-4 font-semibold">Memory before opinion</h2><p className="mt-2 max-w-md text-sm leading-6 text-muted-foreground">Every conclusion links back to a note, commit, issue, test, decision, or prior agent run. Plan changes become proposals; Auto-add can accept one immediately when explicitly enabled.</p></div>}
							{result && <article className="px-5 py-7 sm:px-7"><div className="mb-5 flex flex-wrap items-center justify-between gap-3"><div><div className="eyebrow">{humanize(result.operation)} result</div><div className="mt-1 text-xs text-muted-foreground">{result.run.model} · {result.run.usedFallback ? "deterministic fallback" : `${result.run.inputTokens + result.run.outputTokens} tokens`}</div></div>{result.proposal?.status === "pending" && <Link to="/proposals" className="inline-flex items-center gap-2 rounded-lg border border-amber-400/30 bg-amber-400/10 px-3 py-2 text-xs font-semibold text-amber-700 dark:text-amber-300"><FileDiff className="h-4 w-4" /> Proposal ready <ChevronRight className="h-3 w-3" /></Link>}{result.proposal?.status === "accepted" && <span className="inline-flex items-center gap-2 rounded-lg border border-emerald-500/30 bg-emerald-500/10 px-3 py-2 text-xs font-semibold text-emerald-700 dark:text-emerald-300"><CheckCircle2 className="h-4 w-4" /> Added to board</span>}</div><div className="prose prose-sm max-w-none dark:prose-invert prose-headings:tracking-tight prose-a:text-primary"><ReactMarkdown remarkPlugins={[remarkGfm]}>{result.markdown}</ReactMarkdown></div>{Object.keys(result.citations).length > 0 && <details className="mt-8 rounded-xl border border-border bg-muted/40 p-4"><summary className="cursor-pointer text-xs font-semibold uppercase tracking-wider">Evidence ledger · {Object.keys(result.citations).length} sources</summary><ul className="mt-3 space-y-2">{Object.entries(result.citations).map(([key, value]) => <li key={key} className="flex gap-3 font-mono text-[11px] leading-5"><span className="text-primary">{key}</span><span className="break-all text-muted-foreground">{value}</span></li>)}</ul></details>}</article>}
						</div>
					</section>
				</div>
			)}
		</>
	);
}
