import { useCallback, useEffect, useState } from "react";
import {
	CheckCircle2,
	Database,
	FileCode2,
	FolderSearch2,
	GitPullRequest,
	KeyRound,
	LoaderCircle,
	Play,
	ServerCog,
	Sparkles,
} from "lucide-react";
import { getSystemStatus, requestIndex } from "@backend/api";
import type { SystemStatus } from "@backend/types";
import { LlmProviderPanel } from "@components/ephemeris/LlmProviderPanel";
import { Button } from "@components/ui/Button";
import {
	ErrorState,
	LiveIndicator,
	LoadingState,
	PageHeading,
	formatRelative,
} from "@components/ephemeris/Primitives";
import { useEphemerisLive } from "@lib/useEphemerisLive";

export default function Sources() {
	const [status, setStatus] = useState<SystemStatus | null>(null);
	const [error, setError] = useState<string | null>(null);
	const [queueing, setQueueing] = useState(false);
	const load = useCallback(
		() =>
			getSystemStatus()
				.then((value) => {
					setStatus(value);
					setError(null);
				})
				.catch((reason) =>
					setError(
						reason instanceof Error
							? reason.message
							: "Could not load source status.",
					),
				),
		[],
	);
	useEffect(() => { void load(); }, [load]);
	const { live } = useEphemerisLive(load);
	if (error && !status) return <ErrorState message={error} retry={load} />;
	if (!status) return <LoadingState label="Inspecting source adapters…" />;
	const run = async () => {
		setQueueing(true);
		try {
			await requestIndex();
			window.setTimeout(load, 750);
		} catch (reason) {
			setError(
				reason instanceof Error ? reason.message : "Could not queue index.",
			);
		} finally {
			setQueueing(false);
		}
	};
	const sources = status.sources;
	return (
		<div className="page space-y-7">
			<PageHeading
				eyebrow="Ingestion & integrations"
				title="Source control"
				description="Ephemeris only makes claims it can trace. Configure the evidence adapters that feed project memory."
				actions={
					<>
						<LiveIndicator live={live} />
						<Button
							onClick={() => void run()}
							disabled={queueing || status.index.running}
						>
							{queueing || status.index.running ? (
								<LoaderCircle className="h-4 w-4 animate-spin" />
							) : (
								<Play className="h-4 w-4" />
							)}
							{status.index.running ? "Indexing…" : "Run index"}
						</Button>
					</>
				}
			/>
			{error && (
				<div className="rounded-xl bg-destructive/10 px-4 py-3 text-sm text-destructive">
					{error}
				</div>
			)}
			<section className="grid gap-4 md:grid-cols-2 xl:grid-cols-4">
				{[
					{
						icon: FolderSearch2,
						title: "Obsidian vault",
						state: sources?.vaultRoot ? "Connected" : "Conventional path",
						detail: sources?.vaultRoot ?? "~/Documents/knowledge-base",
						meta:
							sources?.vaultFolders.join(" · ") ||
							"07 Projects · 08 Improvements",
					},
					{
						icon: FileCode2,
						title: "Git repositories",
						state: `${sources?.gitRepositories.length ?? 0} configured`,
						detail:
							sources?.gitRepositories[0] ??
							"Project-linked repositories auto-discovered",
						meta: "branches · commits · status · tests",
					},
					{
						icon: GitPullRequest,
						title: "GitHub",
						state: sources?.githubEnabled ? "Enabled" : "Opt-in",
						detail: sources?.githubEnabled
							? "Issues, pull requests, and actions"
							: "Set Sources__GitHub__Enabled=true",
						meta: "fixed github.com API boundary",
					},
					{
						icon: Sparkles,
						title: "LLM provider",
						state: status.llmProvider?.available ? "Ready" : "Fallback mode",
						detail:
							status.llmProvider?.detail ??
							"Deterministic cited operations remain available",
						meta: status.llmProvider?.model
							? `${status.llmProvider.provider} · ${status.llmProvider.model}`
							: "brief · plan · reconcile · handoff",
					},
				].map(({ icon: Icon, title, state, detail, meta }) => (
					<article
						key={title}
						className="rounded-2xl border border-border bg-card p-5 text-left shadow-sm"
					>
						<div className="flex items-center justify-between">
							<div className="rounded-xl bg-primary/10 p-2.5 text-primary">
								<Icon className="h-5 w-5" />
							</div>
							<span className="inline-flex items-center gap-1.5 rounded-full bg-emerald-500/10 px-2 py-1 text-[9px] font-semibold text-emerald-600 dark:text-emerald-400">
								<CheckCircle2 className="h-3 w-3" /> {state}
							</span>
						</div>
						<h2 className="mt-5 text-sm font-semibold">{title}</h2>
						<p className="mt-2 break-all text-[11px] leading-5 text-muted-foreground">
							{detail}
						</p>
						<div className="mt-4 border-t border-border pt-3 font-mono text-[9px] text-muted-foreground">
							{meta}
						</div>
					</article>
				))}
			</section>
			<LlmProviderPanel onChanged={() => void load()} />
			<div className="grid gap-6 xl:grid-cols-[1.1fr_0.9fr]">
				<section className="rounded-2xl border border-border bg-card text-left shadow-sm">
					<header className="border-b border-border px-5 py-4">
						<h2 className="text-sm font-semibold">Latest ingestion run</h2>
					</header>
					{status.lastIndexRun ? (
						<div className="p-5">
							<div className="flex flex-col justify-between gap-4 sm:flex-row">
								<div>
									<div className="inline-flex items-center gap-2 text-sm font-semibold">
										<span className="h-2 w-2 rounded-full bg-emerald-400" />{" "}
										{status.lastIndexRun.status}
									</div>
									<div className="mt-1 text-[10px] text-muted-foreground">
										{status.lastIndexRun.trigger} ·{" "}
										{formatRelative(status.lastIndexRun.finishedAt)}
									</div>
								</div>
								<div className="grid grid-cols-4 gap-5 text-center">
									{[
										["Projects", status.lastIndexRun.projectsSeen],
										["Docs", status.lastIndexRun.documentsSeen],
										["Repos", status.lastIndexRun.repositoriesSeen],
										["Changed", status.lastIndexRun.evidenceChanged],
									].map(([label, value]) => (
										<div key={String(label)}>
											<div className="font-mono text-lg font-semibold">
												{String(value)}
											</div>
											<div className="text-[9px] uppercase text-muted-foreground">
												{String(label)}
											</div>
										</div>
									))}
								</div>
							</div>
							{status.lastIndexRun.warnings.length > 0 && (
								<div className="mt-5 rounded-xl bg-amber-500/10 p-4">
									<div className="text-[10px] font-semibold uppercase tracking-wider text-amber-700 dark:text-amber-300">
										Warnings
									</div>
									{status.lastIndexRun.warnings.map((warning) => (
										<p
											key={warning}
											className="mt-2 font-mono text-[10px] text-amber-700 dark:text-amber-300"
										>
											{warning}
										</p>
									))}
								</div>
							)}
						</div>
					) : (
						<div className="px-5 py-10 text-center text-xs text-muted-foreground">
							No completed index run yet.
						</div>
					)}
				</section>
				<section className="rounded-2xl border border-border bg-[#0a1020] p-5 text-left text-slate-100 shadow-sm">
					<div className="flex items-center gap-3">
						<ServerCog className="h-5 w-5 text-cyan-300" />
						<div>
							<div className="text-sm font-semibold">
								Local integration surface
							</div>
							<div className="text-[10px] text-slate-400">
								Private-by-default API + MCP
							</div>
						</div>
					</div>
					<dl className="mt-5 space-y-3 font-mono text-[10px]">
						<div className="rounded-lg border border-white/10 bg-white/5 p-3">
							<dt className="mb-1 text-slate-500">SQLite</dt>
							<dd className="break-all text-slate-300">{status.database}</dd>
						</div>
						<div className="rounded-lg border border-white/10 bg-white/5 p-3">
							<dt className="mb-1 flex items-center gap-1 text-slate-500">
								<KeyRound className="h-3 w-3" /> Integration descriptor
							</dt>
							<dd className="break-all text-slate-300">
								{status.integrationDescriptor ??
									"Generated in the Ephemeris data directory"}
							</dd>
						</div>
					</dl>
					<div className="mt-4 flex items-start gap-2 text-[10px] leading-5 text-slate-400">
						<Database className="mt-0.5 h-3.5 w-3.5 shrink-0" /> The descriptor
						is mode 0600 and contains the bearer token used by Celestial and MCP
						clients. It is never returned by this UI.
					</div>
				</section>
			</div>
		</div>
	);
}
