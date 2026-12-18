import { useCallback, useEffect, useState } from "react";
import {
	Bot,
	CheckCircle2,
	CircleAlert,
	CloudCog,
	LoaderCircle,
	ShieldCheck,
} from "lucide-react";
import {
	getLlmProvider,
	testLlmProvider,
	updateLlmProvider,
} from "@backend/api";
import type {
	LlmProviderDescriptor,
	LlmProviderHealth,
} from "@backend/types";
import { Button } from "@components/ui/Button";
import { Input } from "@components/ui/Input";

type ProviderChoice = "disabled" | "ollama" | "claude" | "codex" | "environment";

const defaults: Record<Exclude<ProviderChoice, "environment">, { model: string; endpoint: string }> = {
	disabled: { model: "", endpoint: "" },
	ollama: { model: "", endpoint: "http://127.0.0.1:11434" },
	claude: { model: "sonnet", endpoint: "" },
	codex: { model: "gpt-5.6-sol", endpoint: "" },
};

const descriptions: Record<ProviderChoice, string> = {
	disabled: "Use Ephemeris's deterministic, cited fallback without calling a model.",
	ollama: "Call a model served locally by Ollama on this machine.",
	claude: "Use the authenticated Claude CLI with tools, MCP, and session persistence disabled.",
	codex: "Use the authenticated Codex CLI in an ephemeral, tool-disabled, read-only session.",
	environment: "Use the provider configured by Llm__Provider or the legacy OpenAI-compatible environment settings.",
};

function choiceFor(descriptor: LlmProviderDescriptor): ProviderChoice {
	if (descriptor.source === "environment" || descriptor.provider === "openai-compatible") {
		return "environment";
	}
	if (descriptor.provider === "ollama" || descriptor.provider === "claude" || descriptor.provider === "codex") {
		return descriptor.provider;
	}
	return "disabled";
}

export function LlmProviderPanel({ onChanged }: { onChanged?: () => void }) {
	const [descriptor, setDescriptor] = useState<LlmProviderDescriptor | null>(null);
	const [choice, setChoice] = useState<ProviderChoice>("disabled");
	const [model, setModel] = useState("");
	const [endpoint, setEndpoint] = useState("");
	const [loading, setLoading] = useState(true);
	const [saving, setSaving] = useState(false);
	const [checking, setChecking] = useState(false);
	const [error, setError] = useState<string | null>(null);
	const [health, setHealth] = useState<LlmProviderHealth | null>(null);

	const hydrate = useCallback((value: LlmProviderDescriptor) => {
		setDescriptor(value);
		setChoice(choiceFor(value));
		setModel(value.model);
		setEndpoint(value.endpoint);
	}, []);

	useEffect(() => {
		let active = true;
		void getLlmProvider()
			.then((value) => {
				if (!active) return;
				hydrate(value);
				setError(null);
			})
			.catch((reason) => {
				if (!active) return;
				setError(reason instanceof Error ? reason.message : "Could not load the LLM provider.");
			})
			.finally(() => {
				if (active) setLoading(false);
			});
		return () => { active = false; };
	}, [hydrate]);

	const selectProvider = (next: ProviderChoice) => {
		setChoice(next);
		setHealth(null);
		setError(null);
		if (next === "environment") return;
		const sameProvider = descriptor?.provider === next;
		setModel(sameProvider ? descriptor.model : defaults[next].model);
		setEndpoint(sameProvider ? descriptor.endpoint : defaults[next].endpoint);
	};

	const persist = async () => {
		const value = await updateLlmProvider({ provider: choice, model, endpoint });
		hydrate(value);
		onChanged?.();
		return value;
	};

	const save = async () => {
		setSaving(true);
		setHealth(null);
		try {
			await persist();
			setError(null);
			setHealth({ success: true, message: "Provider selection saved locally." });
		} catch (reason) {
			setError(reason instanceof Error ? reason.message : "Could not save the provider.");
		} finally {
			setSaving(false);
		}
	};

	const check = async () => {
		setChecking(true);
		setHealth(null);
		try {
			await persist();
			const result = await testLlmProvider();
			setHealth(result);
			setError(null);
		} catch (reason) {
			setError(reason instanceof Error ? reason.message : "Could not check the provider.");
		} finally {
			setChecking(false);
		}
	};

	return (
		<section className="rounded-2xl border border-border bg-card text-left shadow-sm">
			<header className="flex flex-col gap-3 border-b border-border px-5 py-4 sm:flex-row sm:items-center sm:justify-between">
				<div className="flex items-center gap-3">
					<div className="rounded-xl bg-primary/10 p-2.5 text-primary">
						<Bot className="h-5 w-5" />
					</div>
					<div>
						<h2 className="text-sm font-semibold">LLM provider</h2>
						<p className="mt-0.5 text-[10px] text-muted-foreground">
							Used by briefs, plans, reconciliation, and feature discovery
						</p>
					</div>
				</div>
				{descriptor && (
					<span className={`inline-flex w-fit items-center gap-1.5 rounded-full px-2.5 py-1 text-[10px] font-semibold ${descriptor.available ? "bg-emerald-500/10 text-emerald-700 dark:text-emerald-300" : "bg-muted text-muted-foreground"}`}>
						{descriptor.available ? <CheckCircle2 className="h-3.5 w-3.5" /> : <CloudCog className="h-3.5 w-3.5" />}
						{descriptor.detail}
					</span>
				)}
			</header>

			{loading ? (
				<div className="flex items-center gap-2 px-5 py-8 text-xs text-muted-foreground">
					<LoaderCircle className="h-4 w-4 animate-spin" /> Loading provider settings…
				</div>
			) : (
				<div className="space-y-5 p-5">
					<div className="grid gap-4 lg:grid-cols-[minmax(0,0.8fr)_minmax(0,1.2fr)]">
						<div>
							<label htmlFor="llm-provider" className="text-xs font-semibold">Provider</label>
							<select
								id="llm-provider"
								value={choice}
								onChange={(event) => selectProvider(event.target.value as ProviderChoice)}
								className="mt-2 flex h-10 w-full rounded-lg border border-input bg-background px-3 py-2 text-sm shadow-sm focus-visible:border-ring focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring/50"
							>
								<option value="disabled">Deterministic fallback</option>
								<option value="ollama">Ollama</option>
								<option value="claude">Claude CLI</option>
								<option value="codex">Codex CLI</option>
								<option value="environment">Environment configuration</option>
							</select>
							<p className="mt-2 text-[11px] leading-5 text-muted-foreground">{descriptions[choice]}</p>
						</div>

						<div className="grid content-start gap-4 sm:grid-cols-2">
							{choice !== "disabled" && choice !== "environment" && (
								<div className={choice === "ollama" ? "" : "sm:col-span-2"}>
									<label htmlFor="llm-model" className="text-xs font-semibold">Model</label>
									<Input
										id="llm-model"
										value={model}
										onChange={(event) => { setModel(event.target.value); setHealth(null); }}
										placeholder={choice === "ollama" ? "For example: gpt-oss:20b" : undefined}
										className="mt-2"
									/>
								</div>
							)}
							{choice === "ollama" && (
								<div>
									<label htmlFor="llm-endpoint" className="text-xs font-semibold">Local endpoint</label>
									<Input
										id="llm-endpoint"
										type="url"
										value={endpoint}
										onChange={(event) => { setEndpoint(event.target.value); setHealth(null); }}
										className="mt-2 font-mono text-xs"
									/>
								</div>
							)}
							{(choice === "disabled" || choice === "environment") && (
								<div className="flex min-h-24 items-center rounded-xl border border-border bg-muted/30 p-4 text-[11px] leading-5 text-muted-foreground sm:col-span-2">
									{choice === "disabled"
										? "No model process or network endpoint will be used. Intelligence operations remain available in fallback mode."
										: descriptor?.source === "environment"
											? `Current environment: ${descriptor.detail}`
											: "No provider is currently configured in the environment."}
								</div>
							)}
						</div>
					</div>

					<div className="flex flex-col gap-3 border-t border-border pt-4 sm:flex-row sm:items-center sm:justify-between">
						<div className="flex items-start gap-2 text-[10px] leading-5 text-muted-foreground">
							<ShieldCheck className="mt-0.5 h-3.5 w-3.5 shrink-0 text-primary" />
							Provider settings contain no API keys. Ollama endpoints are restricted to loopback.
						</div>
						<div className="flex shrink-0 gap-2">
							<Button variant="outline" onClick={() => void check()} disabled={saving || checking}>
								{checking ? <LoaderCircle className="h-4 w-4 animate-spin" /> : <CloudCog className="h-4 w-4" />}
								Check connection
							</Button>
							<Button onClick={() => void save()} disabled={saving || checking}>
								{saving ? <LoaderCircle className="h-4 w-4 animate-spin" /> : <CheckCircle2 className="h-4 w-4" />}
								Save provider
							</Button>
						</div>
					</div>

					{error && (
						<div role="alert" className="flex items-start gap-2 rounded-xl bg-destructive/10 px-4 py-3 text-xs text-destructive">
							<CircleAlert className="mt-0.5 h-4 w-4 shrink-0" /> {error}
						</div>
					)}
					{health && (
						<div role="status" className={`flex items-start gap-2 rounded-xl px-4 py-3 text-xs ${health.success ? "bg-emerald-500/10 text-emerald-700 dark:text-emerald-300" : "bg-amber-500/10 text-amber-700 dark:text-amber-300"}`}>
							{health.success ? <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0" /> : <CircleAlert className="mt-0.5 h-4 w-4 shrink-0" />}
							{health.message}
						</div>
					)}
				</div>
			)}
		</section>
	);
}
