import { useMemo } from "react";
import {
	Background,
	Controls,
	MarkerType,
	MiniMap,
	ReactFlow,
	type Edge,
	type Node,
} from "@xyflow/react";
import "@xyflow/react/dist/style.css";
import type { ProjectGraph as Graph, WorkItemKind, WorkItemRecord } from "@backend/types";
import { kindColor } from "@components/ephemeris/Primitives";

const lane: Record<WorkItemKind, number> = {
	goal: 0,
	milestone: 1,
	task: 2,
	decision: 3,
	risk: 3,
	blocker: 3,
	artifact: 3,
};

export function ProjectGraphView({ graph, onSelect }: { graph: Graph; onSelect?: (item: WorkItemRecord) => void }) {
	const { nodes, edges, byId } = useMemo(() => {
		const counters = new Map<number, number>();
		const byId = new Map(graph.nodes.map((item) => [item.id, item]));
		const nodes: Node[] = graph.nodes.map((item) => {
			const row = lane[item.kind];
			const column = counters.get(row) ?? 0;
			counters.set(row, column + 1);
			return {
				id: item.id,
				position: { x: column * 245 + (row % 2) * 70, y: row * 155 },
				data: {
					label: (
						<div className="min-w-36 text-left">
							<div className="mb-1 font-mono text-[9px] uppercase tracking-[0.18em] opacity-60">{item.kind} · {item.status}</div>
							<div className="max-w-48 text-xs font-semibold leading-4">{item.title}</div>
						</div>
					),
				},
				style: { borderColor: kindColor[item.kind], borderLeftWidth: 3 },
				className: `ephemeris-node node-${item.kind}`,
			};
		});
		const explicit: Edge[] = graph.edges
			.filter((edge) => byId.has(edge.fromId) && byId.has(edge.toId))
			.map((edge) => ({
				id: edge.id,
				source: edge.fromId,
				target: edge.toId,
				label: edge.kind,
				animated: edge.kind === "blocks" || edge.kind === "dependsOn",
				markerEnd: { type: MarkerType.ArrowClosed },
			}));
		const hierarchy: Edge[] = graph.nodes
			.filter((item) => item.parentId && byId.has(item.parentId))
			.map((item) => ({
				id: `parent-${item.id}`,
				source: item.parentId as string,
				target: item.id,
				style: { strokeDasharray: "4 5", opacity: 0.6 },
			}));
		return { nodes, edges: [...hierarchy, ...explicit], byId };
	}, [graph]);

	if (nodes.length === 0) return <div className="flex h-[480px] items-center justify-center text-sm text-slate-400">No graph bodies yet. Run the indexer or add a goal.</div>;

	return (
		<div className="h-[min(68vh,720px)] min-h-[480px] overflow-hidden rounded-2xl border border-slate-700 bg-[#070b16]">
			<ReactFlow
				nodes={nodes}
				edges={edges}
				colorMode="dark"
				fitView
				fitViewOptions={{ padding: 0.2 }}
				minZoom={0.2}
				maxZoom={1.8}
				onNodeClick={(_, node) => {
					const item = byId.get(node.id);
					if (item) onSelect?.(item);
				}}
				proOptions={{ hideAttribution: true }}
			>
				<Background gap={28} size={1} />
				<MiniMap nodeColor={(node) => kindColor[byId.get(node.id)?.kind ?? "task"]} maskColor="rgb(7 11 22 / 0.7)" />
				<Controls />
			</ReactFlow>
		</div>
	);
}
