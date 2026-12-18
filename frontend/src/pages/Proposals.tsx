import { useCallback, useEffect, useMemo, useState } from "react";
import {
	Check,
	FileDiff,
	FileText,
	LoaderCircle,
	ShieldCheck,
	X,
} from "lucide-react";
import { acceptProposal, listProposals, rejectProposal } from "@backend/api";
import type { ProposalRecord, ProposalStatus } from "@backend/types";
import { Button } from "@components/ui/Button";
import {
	EmptyState,
	ErrorState,
	LoadingState,
	PageHeading,
	formatRelative,
	humanize,
} from "@components/ephemeris/Primitives";
import { useEphemerisLive } from "@lib/useEphemerisLive";
import { cn } from "@lib/utils";

const filters: (ProposalStatus | "all")[] = [
	"pending",
	"all",
	"accepted",
	"rejected",
	"stale",
	"failed",
];

function Diff({ value }: { value: string }) {
	return (
		<pre className="overflow-auto bg-[#070b16] p-4 font-mono text-[11px] leading-5 text-slate-300">
			{value.split("\n").map((line, index) => (
				<div
					key={`${index}-${line}`}
					className={cn(
						"min-w-max px-2",
						line.startsWith("+") &&
							!line.startsWith("+++") &&
							"bg-emerald-500/10 text-emerald-300",
						line.startsWith("-") &&
							!line.startsWith("---") &&
							"bg-rose-500/10 text-rose-300",
						line.startsWith("@@") && "text-sky-300",
						(line.startsWith("+++") || line.startsWith("---")) &&
							"font-semibold text-violet-300",
					)}
				>
					<span className="mr-4 inline-block w-8 select-none text-right text-slate-600">
						{index + 1}
					</span>
					{line || " "}
				</div>
			))}
		</pre>
	);
}

export default function Proposals() {
	const [proposals, setProposals] = useState<ProposalRecord[] | null>(null);
	const [filter, setFilter] = useState<ProposalStatus | "all">("pending");
	const [selectedId, setSelectedId] = useState<string | null>(null);
	const [busy, setBusy] = useState<string | null>(null);
	const [error, setError] = useState<string | null>(null);
	const load = useCallback(
		() =>
			listProposals()
				.then((value) => {
					setProposals(value);
					setError(null);
				})
				.catch((reason) =>
					setError(
						reason instanceof Error
							? reason.message
							: "Could not load proposals.",
					),
				),
		[],
	);
	useEffect(() => { void load(); }, [load]);
	useEphemerisLive(load);
	const visible = useMemo(
		() =>
			(proposals ?? []).filter(
				(item) => filter === "all" || item.status === filter,
			),
		[proposals, filter],
	);
	const selected =
		visible.find((item) => item.id === selectedId) ?? visible[0] ?? null;

	const review = async (proposal: ProposalRecord, accept: boolean) => {
		if (
			accept &&
			!window.confirm(`Write this proposal to ${proposal.targetPath}?`)
		)
			return;
		setBusy(proposal.id);
		setError(null);
		try {
			const result = accept
				? await acceptProposal(proposal.id)
				: await rejectProposal(proposal.id);
			if (!result.success) setError(result.message);
			await load();
		} catch (reason) {
			setError(
				reason instanceof Error ? reason.message : "Could not review proposal.",
			);
		} finally {
			setBusy(null);
		}
	};

	if (error && !proposals) return <ErrorState message={error} retry={load} />;
	if (!proposals) return <LoadingState label="Loading proposal ledger…" />;
	return (
		<div className="page space-y-7">
			<PageHeading
				eyebrow="Human approval boundary"
				title="Proposal review"
				description="LLM plans and reconciliations cannot mutate your vault until you inspect and accept the exact Markdown diff."
				actions={
					<div className="inline-flex items-center gap-2 rounded-lg border border-emerald-500/20 bg-emerald-500/10 px-3 py-2 text-[11px] font-medium text-emerald-700 dark:text-emerald-300">
						<ShieldCheck className="h-4 w-4" /> Stale-file guard active
					</div>
				}
			/>
			{error && (
				<div className="rounded-xl bg-destructive/10 px-4 py-3 text-sm text-destructive">
					{error}
				</div>
			)}
			<div className="flex gap-1 overflow-x-auto rounded-xl border border-border bg-card p-1">
				{filters.map((value) => (
					<button
						key={value}
						type="button"
						onClick={() => {
							setFilter(value);
							setSelectedId(null);
						}}
						className={cn(
							"rounded-lg px-3 py-2 text-xs font-medium",
							filter === value
								? "bg-primary text-primary-foreground"
								: "text-muted-foreground hover:bg-muted",
						)}
					>
						{humanize(value)}
						{value !== "all" && (
							<span className="ml-2 opacity-60">
								{proposals.filter((item) => item.status === value).length}
							</span>
						)}
					</button>
				))}
			</div>
			{visible.length === 0 ? (
				<EmptyState
					icon={FileDiff}
					title={
						filter === "pending"
							? "Review queue clear"
							: `No ${filter} proposals`
					}
					copy={
						filter === "pending"
							? "Ask Ephemeris to plan or reconcile a project. Any suggested Markdown change will appear here first."
							: "There are no proposals in this state."
					}
				/>
			) : (
				<div className="grid min-h-[620px] overflow-hidden rounded-2xl border border-border bg-card shadow-sm lg:grid-cols-[340px_1fr]">
					<aside className="border-b border-border lg:border-b-0 lg:border-r">
						<div className="border-b border-border px-4 py-3 text-left text-[10px] font-semibold uppercase tracking-wider text-muted-foreground">
							{visible.length} proposal{visible.length === 1 ? "" : "s"}
						</div>
						<div className="max-h-[620px] overflow-y-auto">
							{visible.map((item) => (
								<button
									key={item.id}
									type="button"
									onClick={() => setSelectedId(item.id)}
									className={cn(
										"block w-full border-b border-border px-4 py-4 text-left",
										selected?.id === item.id
											? "bg-primary/8"
											: "hover:bg-muted/40",
									)}
								>
									<div className="flex items-start gap-3">
										<div className="rounded-lg bg-primary/10 p-2 text-primary">
											<FileText className="h-4 w-4" />
										</div>
										<div className="min-w-0 flex-1">
											<div className="line-clamp-2 text-xs font-semibold leading-5">
												{item.title}
											</div>
											<div className="mt-1 line-clamp-2 text-[10px] leading-4 text-muted-foreground">
												{item.summary}
											</div>
											<div className="mt-3 flex items-center justify-between">
												<span
													className={cn(
														"rounded px-1.5 py-0.5 text-[9px] font-semibold",
														item.status === "pending"
															? "bg-amber-500/10 text-amber-600"
															: "bg-muted text-muted-foreground",
													)}
												>
													{item.status}
												</span>
												<span className="text-[9px] text-muted-foreground">
													{formatRelative(item.createdAt)}
												</span>
											</div>
										</div>
									</div>
								</button>
							))}
						</div>
					</aside>
					{selected && (
						<section className="min-w-0 text-left">
							<header className="flex flex-col gap-4 border-b border-border px-5 py-4 sm:flex-row sm:items-center sm:justify-between">
								<div className="min-w-0">
									<h2 className="truncate text-sm font-semibold">
										{selected.title}
									</h2>
									<div className="mt-1 truncate font-mono text-[9px] text-muted-foreground">
										{selected.targetPath}
									</div>
								</div>
								{selected.status === "pending" && (
									<div className="flex shrink-0 gap-2">
										<Button
											variant="outline"
											size="sm"
											onClick={() => void review(selected, false)}
											disabled={busy === selected.id}
										>
											{busy === selected.id ? (
												<LoaderCircle className="h-3.5 w-3.5 animate-spin" />
											) : (
												<X className="h-3.5 w-3.5" />
											)}{" "}
											Reject
										</Button>
										<Button
											size="sm"
											onClick={() => void review(selected, true)}
											disabled={busy === selected.id}
										>
											{busy === selected.id ? (
												<LoaderCircle className="h-3.5 w-3.5 animate-spin" />
											) : (
												<Check className="h-3.5 w-3.5" />
											)}{" "}
											Accept & write
										</Button>
									</div>
								)}
							</header>
							<div className="border-b border-border px-5 py-3 text-[10px] text-muted-foreground">
								<span className="font-semibold text-foreground">Safety:</span>{" "}
								target containment, symlink refusal, SHA-256 stale check, and
								atomic replacement are enforced server-side.
							</div>
							<Diff value={selected.diff} />
						</section>
					)}
				</div>
			)}
		</div>
	);
}
