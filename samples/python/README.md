# Python sample

[`chat.py`](chat.py) calls Azure OpenAI through Ledgergate with the standard [OpenAI Python SDK](https://github.com/openai/openai-python): a chat call, a streamed chat call and an embedding. The only change from calling OpenAI directly is the base URL:

```python
client = OpenAI(base_url="http://localhost:8080/v1", api_key="unused")
```

The model name is your Azure OpenAI deployment name. The key the app sends is dropped by Ledgergate, which adds its own Azure key upstream.

## Run it against the mock (no Azure needed)

From the repository root:

```bash
./samples/demo.sh
```

The script builds Ledgergate, starts the mock Azure OpenAI and the gateway, runs this sample in a virtual environment, and prints the audit events the gateway wrote, one per call. It needs the .NET 10 SDK, Python 3.9 or later, and curl.

## Run it against your Azure OpenAI resource

```bash
export Ledgergate__Upstream__Endpoint=https://YOUR-RESOURCE.openai.azure.com/
export Ledgergate__Upstream__ApiKey=YOUR-AZURE-OPENAI-KEY
dotnet run --project src/Ledgergate.Gateway --no-launch-profile --urls http://localhost:8080

# in another terminal
pip install -r samples/python/requirements.txt
LEDGERGATE_MODEL=YOUR-CHAT-DEPLOYMENT LEDGERGATE_EMBEDDING_MODEL=YOUR-EMBEDDING-DEPLOYMENT python samples/python/chat.py
```

Each call prints one audit event as a JSON line on the gateway's stdout.
