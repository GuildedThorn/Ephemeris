import { lazy } from "react";
import {
	createBrowserRouter,
	createRoutesFromElements,
	Route,
} from "react-router-dom";

import MainLayout from "@layouts/MainLayout";
import ProtectedRouter from "@routes/ProtectedRouter";
import App from "@pages/App"; // landing page loads eagerly (most-visited route)

// Everything else is code-split so a route only ships its own JS.
const Login = lazy(() => import("@pages/Login"));
const Register = lazy(() => import("@pages/Register"));
const Dashboard = lazy(() => import("@pages/Dashboard"));
const Pulse = lazy(() => import("@pages/Pulse"));
const Projects = lazy(() => import("@pages/Projects"));
const ProjectWorkspace = lazy(() => import("@pages/ProjectWorkspace"));
const Proposals = lazy(() => import("@pages/Proposals"));
const Sources = lazy(() => import("@pages/Sources"));
const Settings = lazy(() => import("@pages/Settings"));
const NotFound = lazy(() => import("@pages/NotFound"));

export const router = createBrowserRouter(
	createRoutesFromElements(
		<Route element={<MainLayout />}>
			{/* Public */}
			<Route index element={<App />} />
			<Route path="login" element={<Login />} />
			<Route path="register" element={<Register />} />

			{/* Authenticated */}
			<Route element={<ProtectedRouter />}>
				<Route path="dashboard" element={<Dashboard />} />
				<Route path="pulse" element={<Pulse />} />
				<Route path="projects" element={<Projects />} />
				<Route path="projects/:id" element={<ProjectWorkspace />} />
				<Route path="proposals" element={<Proposals />} />
				<Route path="sources" element={<Sources />} />
				<Route path="settings" element={<Settings />} />
			</Route>

			<Route path="*" element={<NotFound />} />
		</Route>,
	),
);
