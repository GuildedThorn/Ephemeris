import { useCallback, useEffect, useMemo, useState } from "react";
import { Link, useNavigate } from "react-router-dom";
import { ArrowUpRight, FolderGit2, Plus, Search, X } from "lucide-react";
import { createProject, listProjects } from "@backend/api";
import type { ProjectSummary } from "@backend/types";
import { Button } from "@components/ui/Button";
import { Input } from "@components/ui/Input";
import { Textarea } from "@components/ui/TextArea";
import {
	EmptyState,
	ErrorState,
	HealthBadge,
	LoadingState,
	PageHeading,
	ProgressBar,
	formatRelative,
} from "@components/ephemeris/Primitives";
import { useEphemerisLive } from "@lib/useEphemerisLive";

export default function Projects() {
	const navigate = useNavigate();
	const [projects, setProjects] = useState<ProjectSummary[] | null>(null);
	const [query, setQuery] = useState("");
	const [creating, setCreating] = useState(false);
	const [name, setName] = useState("");
	const [summary, setSummary] = useState("");
	const [repositoryPath, setRepositoryPath] = useState("");
	const [error, setError] = useState<string | null>(null);
	const load = useCallback(
		() =>
			listProjects()
				.then((value) => {
					setProjects(value);
					setError(null);
				})
				.catch((reason) =>
					setError(
						reason instanceof Error
							? reason.message
							: "Could not load projects.",
					),
				),
		[],
	);
	useEffect(() => { void load(); }, [load]);
	useEphemerisLive(load);
	const filtered = useMemo(
		() =>
			(projects ?? []).filter(({ project }) =>
				`${project.name} ${project.summary} ${project.tags.join(" ")}`
					.toLowerCase()
					.includes(query.toLowerCase()),
			),
		[projects, query],
	);

	const submit = async (event: React.FormEvent) => {
		event.preventDefault();
		if (!name.trim()) return;
		try {
			const project = await createProject({
				name: name.trim(),
				summary: summary.trim(),
				repositoryPath: repositoryPath.trim() || undefined,
			});
			setName("");
			setSummary("");
			setRepositoryPath("");
			setCreating(false);
			await load();
			navigate(`/projects/${project.slug}`);
		} catch (reason) {
			setError(
				reason instanceof Error ? reason.message : "Could not create project.",
			);
		}
	};

	if (error && !projects) return <ErrorState message={error} retry={load} />;
	if (!projects) return <LoadingState />;
	return (
		<div className="page space-y-7">
			<PageHeading
				eyebrow="Portfolio"
				title="Project systems"
				description="A durable execution model built from plans, source code, tests, decisions, and agent work."
				actions={
					<Button onClick={() => setCreating((value) => !value)}>
						{creating ? (
							<X className="h-4 w-4" />
						) : (
							<Plus className="h-4 w-4" />
						)}
						{creating ? "Cancel" : "New project"}
					</Button>
				}
			/>
			{creating && (
				<form
					onSubmit={submit}
					className="grid gap-4 rounded-2xl border border-primary/20 bg-primary/5 p-5 text-left lg:grid-cols-[1fr_1.5fr_1fr_auto]"
				>
					<div>
						<label className="field-label">Project name</label>
						<Input
							value={name}
							onChange={(e) => setName(e.target.value)}
							autoFocus
							placeholder="Ephemeris"
						/>
					</div>
					<div>
						<label className="field-label">Intent</label>
						<Textarea
							value={summary}
							onChange={(e) => setSummary(e.target.value)}
							rows={1}
							placeholder="What outcome should this system create?"
						/>
					</div>
					<div>
						<label className="field-label">Repository path</label>
						<Input
							value={repositoryPath}
							onChange={(e) => setRepositoryPath(e.target.value)}
							className="font-mono text-xs"
							placeholder="~/Games/project"
						/>
					</div>
					<Button type="submit" className="self-end" disabled={!name.trim()}>
						Create system
					</Button>
				</form>
			)}
			{error && (
				<div className="rounded-xl bg-destructive/10 px-4 py-3 text-sm text-destructive">
					{error}
				</div>
			)}
			<div className="relative max-w-xl">
				<Search className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted-foreground" />
				<Input
					value={query}
					onChange={(e) => setQuery(e.target.value)}
					className="pl-9"
					placeholder="Search projects, intent, or tags…"
				/>
			</div>
			{filtered.length === 0 ? (
				<EmptyState
					icon={FolderGit2}
					title={
						projects.length ? "No matching system" : "No projects indexed yet"
					}
					copy={
						projects.length
							? "Try a wider search."
							: "Ephemeris discovers projects automatically, or you can create one manually."
					}
				/>
			) : (
				<div className="grid gap-4 md:grid-cols-2">
					{filtered.map(({ project, metrics, nextActions }) => (
						<Link
							key={project.id}
							to={`/projects/${project.slug}`}
							className="group rounded-2xl border border-border bg-card p-5 text-left shadow-sm transition hover:border-primary/30 hover:shadow-lg"
						>
							<div className="flex items-start justify-between gap-3">
								<div>
									<div className="mb-2 flex items-center gap-2">
										<HealthBadge health={project.health} />
										<span className="font-mono text-[10px] uppercase text-muted-foreground">
											{project.status}
										</span>
									</div>
									<h2 className="text-xl font-semibold tracking-tight">
										{project.name}
									</h2>
								</div>
								<ArrowUpRight className="h-4 w-4 text-muted-foreground group-hover:text-primary" />
							</div>
							<p className="mt-2 line-clamp-2 min-h-10 text-xs leading-5 text-muted-foreground">
								{project.summary || "No project intent documented yet."}
							</p>
							<div className="mt-5 grid grid-cols-[1fr_auto] items-center gap-5">
								<div>
									<div className="mb-2 flex justify-between text-[10px] text-muted-foreground">
										<span>
											{metrics.completedTasks} complete · {metrics.openTasks}{" "}
											open
										</span>
										<span>{metrics.progress}%</span>
									</div>
									<ProgressBar value={metrics.progress} />
								</div>
								<div className="text-right">
									<div className="font-mono text-lg font-semibold">
										{metrics.evidence}
									</div>
									<div className="text-[9px] uppercase text-muted-foreground">
										sources
									</div>
								</div>
							</div>
							{nextActions[0] && (
								<div className="mt-5 rounded-xl bg-muted/50 px-3 py-2.5">
									<div className="text-[9px] uppercase tracking-wider text-muted-foreground">
										Next action
									</div>
									<div className="mt-1 truncate text-xs font-medium">
										{nextActions[0].title}
									</div>
								</div>
							)}
							<div className="mt-4 flex items-center justify-between text-[10px] text-muted-foreground">
								<span className="truncate font-mono">
									{project.repositoryPath ||
										project.primarySourcePath ||
										"manual"}
								</span>
								<span className="shrink-0 pl-3">
									{formatRelative(project.lastActivityAt)}
								</span>
							</div>
						</Link>
					))}
				</div>
			)}
		</div>
	);
}
