# Langfuse tracing (DEV/TEST)

## Configure keys (development)
1. Open `MindIxDb/appsettings.Development.json`.
2. Set the Langfuse keys:
   ```json
   "Langfuse": {
     "Enabled": true,
     "Host": "https://cloud.langfuse.com",
     "PublicKey": "pk_...",
     "SecretKey": "sk_...",
     "LogPayloads": true
   }
   ```

## What is logged
- **Development:** `LogPayloads` controls whether full prompts and full model outputs are sent. When `LogPayloads=true`, tags include `input.text`, `prompt.text`, and `output.text`.
- **Production:** payload logging is **forced off**, even if the config says `LogPayloads=true`. Only hashes (`prompt.hash`, `output.hash`) are recorded.

## Verify a trace in Langfuse
1. Run the API in Development and send a chat message via the UI or SignalR.
2. Open Langfuse → **Traces**.
3. Look for a trace with:
   - Root activity **`chat.message`**
   - Child activities **`llm.call`**
4. Confirm tags are present:
   - `user.id`, `chat.id`, `message.length`
   - `llm.provider`, `llm.model`, `llm.latency.ms`
   - `prompt.text` / `output.text` in Development when `LogPayloads=true`

## Production safety guard
In Production, the application forces `LogPayloads=false` regardless of configuration to prevent prompt/output exposure.
