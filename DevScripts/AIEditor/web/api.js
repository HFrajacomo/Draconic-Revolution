// Calls to the AI Editor server (ai_editor.py). Changes carry X-AI-Editor, which the server requires
export async function api(method, path, body){
	const options = {method, headers: {"X-AI-Editor": "1"}};

	if(body !== undefined){
		options.headers["Content-Type"] = "application/json";
		options.body = JSON.stringify(body);
	}

	const response = await fetch(path, options);
	const data = await response.json().catch(() => ({error: `${response.status} ${response.statusText}`}));

	if(!response.ok)
		throw new Error(data.error || `${response.status} ${response.statusText}`);

	return data;
}

export function query(params){
	return Object.entries(params).map(([k, v]) => `${encodeURIComponent(k)}=${encodeURIComponent(v)}`).join("&");
}
