"""Call Azure OpenAI through Ledgergate with the standard OpenAI Python SDK.

The only change from calling OpenAI directly is the base URL. The model is your
Azure OpenAI deployment name. The API key the app sends is dropped by Ledgergate,
which adds its own Azure key upstream, so the app never holds that key.

    LEDGERGATE_URL=http://localhost:8080/v1 LEDGERGATE_MODEL=gpt-4o-mini python chat.py
"""

import os

from openai import OpenAI

base_url = os.environ.get("LEDGERGATE_URL", "http://localhost:8080/v1")
model = os.environ.get("LEDGERGATE_MODEL", "gpt-4o-mini")

# The one-line change: point the SDK at Ledgergate instead of api.openai.com.
client = OpenAI(base_url=base_url, api_key="unused-ledgergate-adds-the-azure-key")

print(f"Calling {model} through {base_url}\n")

completion = client.chat.completions.create(
    model=model,
    messages=[{"role": "user", "content": "Say hello in one sentence."}],
)
print("Chat:", completion.choices[0].message.content)
print("Tokens:", completion.usage.prompt_tokens, "in,", completion.usage.completion_tokens, "out\n")

print("Streamed: ", end="", flush=True)
stream = client.chat.completions.create(
    model=model,
    messages=[{"role": "user", "content": "Say hello in one sentence."}],
    stream=True,
)
for chunk in stream:
    # Ledgergate asks Azure for token usage on streamed calls but removes the extra
    # usage-only chunk, so code like this that assumes every chunk has a choice keeps working.
    print(chunk.choices[0].delta.content or "", end="", flush=True)
print("\n")

embedding = client.embeddings.create(model=os.environ.get("LEDGERGATE_EMBEDDING_MODEL", "text-embedding-3-small"), input="hello")
print("Embedding dimensions:", len(embedding.data[0].embedding))
