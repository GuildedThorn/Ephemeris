import BasicInfoForm from "@components/UserSettings/BasicInfoForm";
import SecurityKeysForm from "@components/UserSettings/SecurityKeysForm";

export default function Settings() {
	return (
		<div className="page max-w-2xl space-y-8 text-left">
			<div><div className="eyebrow text-primary">Identity & security</div><h1 className="mt-2 text-3xl font-semibold">Settings</h1></div>

			<section className="panel p-6">
				<BasicInfoForm />
			</section>

			<section className="panel p-6">
				<SecurityKeysForm />
			</section>
		</div>
	);
}
