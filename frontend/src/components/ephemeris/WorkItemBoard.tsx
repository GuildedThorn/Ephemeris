import { useState } from "react";
import { Plus, Trash2 } from "lucide-react";
import { createWorkItem, deleteWorkItem, updateWorkItem } from "@backend/api";
import type { WorkItemRecord, WorkItemStatus } from "@backend/types";
import { Button } from "@components/ui/Button";
import { Input } from "@components/ui/Input";
import { KindIcon, PriorityMarks, StatusBadge, formatRelative, humanize } from "@components/ephemeris/Primitives";
import { cn } from "@lib/utils";

const columns: WorkItemStatus[] = ["planned", "ready", "inProgress", "blocked", "done"];

export function WorkItemBoard({ projectId, items, onChanged }: { projectId: string; items: WorkItemRecord[]; onChanged: () => void }) {
	const [title, setTitle] = useState("");
	const [busy, setBusy] = useState<string | null>(null);
	const [error, setError] = useState<string | null>(null);

	const add = async (event: React.FormEvent) => {
		event.preventDefault();
		if (!title.trim()) return;
		setBusy("new"); setError(null);
		try {
			await createWorkItem(projectId, { kind: "task", title: title.trim(), status: "ready", priority: 2 });
			setTitle(""); onChanged();
		} catch (reason) { setError(reason instanceof Error ? reason.message : "Could not create task."); }
		finally { setBusy(null); }
	};

	const move = async (item: WorkItemRecord, status: WorkItemStatus) => {
		setBusy(item.id); setError(null);
		try { await updateWorkItem(item.id, { status, progress: status === "done" ? 100 : item.progress }); onChanged(); }
		catch (reason) { setError(reason instanceof Error ? reason.message : "Could not update task."); }
		finally { setBusy(null); }
	};

	const remove = async (item: WorkItemRecord) => {
		if (!window.confirm(`Delete “${item.title}”?`)) return;
		setBusy(item.id);
		try { await deleteWorkItem(item.id); onChanged(); }
		catch (reason) { setError(reason instanceof Error ? reason.message : "Could not delete task."); }
		finally { setBusy(null); }
	};

	const tasks = items.filter((item) => item.kind === "task" && item.status !== "dropped");
	return (
		<div>
			<form onSubmit={add} className="mb-4 flex gap-2"><Input value={title} onChange={(event) => setTitle(event.target.value)} placeholder="Add a concrete next action…" aria-label="New task title" /><Button type="submit" disabled={busy === "new" || !title.trim()}><Plus className="h-4 w-4" /> Add task</Button></form>
			{error && <p className="mb-3 rounded-lg bg-destructive/10 px-3 py-2 text-sm text-destructive">{error}</p>}
			<div className="grid gap-3 overflow-x-auto pb-2 xl:grid-cols-5">
				{columns.map((status) => {
					const group = tasks.filter((item) => item.status === status || (status === "planned" && item.status === "proposed"));
					return <section key={status} className="min-w-[230px] rounded-xl border border-border bg-muted/30 p-2.5 text-left"><header className="mb-2 flex items-center justify-between px-1"><div className="text-[11px] font-semibold uppercase tracking-wider text-muted-foreground">{humanize(status)}</div><span className="rounded-full bg-background px-2 py-0.5 font-mono text-[10px] text-muted-foreground">{group.length}</span></header><div className="space-y-2">{group.map((item) => <article key={item.id} className={cn("group rounded-lg border border-border bg-card p-3 shadow-sm", busy === item.id && "opacity-50")}><div className="flex items-start gap-2"><KindIcon kind={item.kind} className="mt-0.5 shrink-0 text-primary" /><div className="min-w-0 flex-1"><div className="text-xs font-medium leading-5">{item.title}</div><div className="mt-2 flex items-center justify-between"><PriorityMarks priority={item.priority} /><span className="text-[9px] text-muted-foreground">{formatRelative(item.updatedAt)}</span></div></div></div><div className="mt-3 flex items-center gap-1.5"><select value={item.status} onChange={(event) => void move(item, event.target.value as WorkItemStatus)} className="min-w-0 flex-1 rounded-md border border-border bg-background px-1.5 py-1 text-[10px] outline-none focus:border-primary" aria-label={`Status for ${item.title}`}>{columns.map((value) => <option key={value} value={value}>{humanize(value)}</option>)}</select>{item.origin === "manual" && <button type="button" onClick={() => void remove(item)} className="rounded-md p-1 text-muted-foreground opacity-0 hover:bg-destructive/10 hover:text-destructive group-hover:opacity-100" aria-label={`Delete ${item.title}`}><Trash2 className="h-3.5 w-3.5" /></button>}</div></article>)}{group.length === 0 && <div className="rounded-lg border border-dashed border-border px-3 py-5 text-center text-[10px] text-muted-foreground">Clear orbit</div>}</div></section>;
				})}
			</div>
			<div className="mt-3 flex flex-wrap gap-2">{tasks.filter((item) => item.status === "dropped").map((item) => <StatusBadge key={item.id} status={item.status} />)}</div>
		</div>
	);
}
