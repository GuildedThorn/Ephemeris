import { useEffect, useRef, useState } from "react";
import * as signalR from "@microsoft/signalr";

export function useEphemerisLive(onChange?: () => void) {
	const callback = useRef(onChange);
	const [live, setLive] = useState(false);
	const [revision, setRevision] = useState(0);

	useEffect(() => {
		callback.current = onChange;
	}, [onChange]);

	useEffect(() => {
		const changed = () => {
			setRevision((value) => value + 1);
			callback.current?.();
		};
		const connection = new signalR.HubConnectionBuilder()
			.withUrl("/hub")
			.withAutomaticReconnect()
			.build();
		connection.on("EphemerisChanged", changed);
		connection.on("IndexCompleted", changed);
		connection.onreconnecting(() => setLive(false));
		connection.onreconnected(() => setLive(true));
		connection.onclose(() => setLive(false));
		connection.start().then(() => setLive(true)).catch(() => setLive(false));
		return () => {
			void connection.stop();
		};
	}, []);

	return { live, revision };
}
