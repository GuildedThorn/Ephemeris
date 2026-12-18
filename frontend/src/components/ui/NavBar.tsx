import { Link, NavLink } from "react-router-dom";
import { Activity, DatabaseZap, FileDiff, FolderKanban, Gauge, LogIn, LogOut, Settings, UserPlus } from "lucide-react";
import { cn } from "@lib/utils";
import { useAuth } from "@components/AuthContext";
import { ThemeToggle } from "@components/ui/ThemeToggle";
import { logout } from "@backend/api";

const links = [
	{ to: "/dashboard", label: "Control", icon: Gauge },
	{ to: "/pulse", label: "Pulse", icon: Activity },
	{ to: "/projects", label: "Projects", icon: FolderKanban },
	{ to: "/proposals", label: "Proposals", icon: FileDiff },
	{ to: "/sources", label: "Sources", icon: DatabaseZap },
];

export default function NavBar() {
	const { isAuthenticated, user, loading, refresh } = useAuth();
	const handleLogout = async () => {
		await logout();
		await refresh();
	};

	return (
		<div className="sticky top-0 z-50 border-b border-border/80 bg-background/80 backdrop-blur-xl">
			<nav className="shell-width flex h-16 items-center justify-between gap-3">
				<Link to={isAuthenticated ? "/dashboard" : "/"} className="group flex shrink-0 items-center gap-2.5">
					<span className="relative flex h-8 w-8 items-center justify-center rounded-xl bg-[#111831] text-cyan-300 shadow-sm">
						<span className="absolute inset-1.5 rounded-full border border-indigo-400/40" />
						<span className="h-1.5 w-1.5 rounded-full bg-cyan-300 shadow-[0_0_8px_currentColor]" />
					</span>
					<span className="text-base font-semibold tracking-[-0.035em]">Ephemeris</span>
				</Link>
				{isAuthenticated && (
					<div className="hidden items-center gap-1 md:flex">
						{links.map(({ to, label, icon: Icon }) => (
							<NavLink key={to} to={to} className={({ isActive }) => cn("nav-link", isActive && "bg-primary/10 text-primary")}>
								<Icon className="h-3.5 w-3.5" /> {label}
							</NavLink>
						))}
					</div>
				)}
				<div className="flex items-center gap-1">
					<ThemeToggle />
					{loading ? null : isAuthenticated ? (
						<>
							<NavLink to="/settings" className={({ isActive }) => cn("nav-link", isActive && "bg-primary/10 text-primary")} aria-label="Settings">
								<Settings className="h-4 w-4" /><span className="hidden xl:inline">{user?.name ?? "Settings"}</span>
							</NavLink>
							<button type="button" onClick={handleLogout} className="nav-link" aria-label="Log out">
								<LogOut className="h-4 w-4" /><span className="hidden xl:inline">Logout</span>
							</button>
						</>
					) : (
						<>
							<Link to="/login" className="nav-link"><LogIn className="h-4 w-4" /> <span className="hidden sm:inline">Login</span></Link>
							<Link to="/register" className="inline-flex h-9 items-center gap-1.5 rounded-lg bg-primary px-3 text-xs font-semibold text-primary-foreground hover:text-primary-foreground"><UserPlus className="h-3.5 w-3.5" /> Register</Link>
						</>
					)}
				</div>
			</nav>
			{isAuthenticated && (
				<nav className="shell-width flex gap-1 overflow-x-auto pb-2 md:hidden" aria-label="Mobile navigation">
					{links.map(({ to, label, icon: Icon }) => (
						<NavLink key={to} to={to} className={({ isActive }) => cn("nav-link min-w-max", isActive && "bg-primary/10 text-primary")}>
							<Icon className="h-3.5 w-3.5" /> {label}
						</NavLink>
					))}
				</nav>
			)}
		</div>
	);
}
