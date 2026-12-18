export default function Footer() {
	return (
		<div className="border-t border-border px-3">
			<footer className="mx-auto flex max-w-7xl flex-col items-center justify-between gap-2 px-4 py-7 text-xs text-muted-foreground sm:flex-row sm:px-0">
				<span>&copy; {new Date().getFullYear()} Ephemeris · local-first project intelligence</span>
				<span className="font-mono text-[10px]">Evidence before confidence · proposals before mutation</span>
			</footer>
		</div>
	);
}
