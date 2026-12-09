"""A local stand-in for an Ollama / chat-completions server, for the things_aiinfluence test word (R-94 lane, AIINFLUENCE_COMPAT.md).

    python -I tools/aiinfluence/ollama_stub.py [--port 17434] [--selftest]

127.0.0.1 only. No model, no internet, no LLM: every POST gets the same fixed JSON, in the shapes of Ollama /api/chat, /api/generate and
OpenAI-style /v1/chat/completions at once, so whichever AIInfluence asks for finds its field. GET (a connection test) answers an Ollama-style
tag list. Each request is appended to the temp folder (cwe_aii_stub.log) as 'METHOD path bytes stream=<x>' for the word to read. Ctrl+C ends it.
"""
import json
import os
import sys
import tempfile
from http.server import BaseHTTPRequestHandler, HTTPServer

LOG = os.path.join(tempfile.gettempdir(), "cwe_aii_stub.log")
REPLY = {"dialogue": "Well met, traveller. The roads are quiet today.", "response": "Well met, traveller. The roads are quiet today.", "emotion": "neutral", "actions": []}


def body_for(path, stream):
    text = json.dumps(REPLY)
    if "/v1/" in path or "completions" in path:
        return {"id": "stub", "object": "chat.completion", "choices": [{"index": 0, "message": {"role": "assistant", "content": text}, "finish_reason": "stop"}]}
    return {"model": "stub", "created_at": "2026-11-27T00:00:00Z", "message": {"role": "assistant", "content": text}, "response": text, "done": True, "done_reason": "stop"}


class H(BaseHTTPRequestHandler):
    def _log(self, n, stream):
        with open(LOG, "a", encoding="utf-8") as f:
            f.write("%s %s %d stream=%s\n" % (self.command, self.path, n, stream))

    def _send(self, obj):
        data = (json.dumps(obj) + "\n").encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        self._log(0, "-")
        self._send({"models": [{"name": "stub", "model": "stub"}], "version": "0.0.0-stub"})

    def do_POST(self):
        n = int(self.headers.get("Content-Length") or 0)
        raw = self.rfile.read(n) if n else b""
        stream = "?"
        try:
            stream = str(json.loads(raw.decode("utf-8", "replace")).get("stream"))
        except Exception:
            pass
        self._log(n, stream)
        self._send(body_for(self.path, stream))   # one JSON object: valid as a whole reply and as a one-line stream ending in done

    def log_message(self, *a):
        pass


def main(argv):
    port = 17434
    if "--port" in argv:
        port = int(argv[argv.index("--port") + 1])
    if "--selftest" in argv:
        assert json.loads(json.dumps(body_for("/api/chat", "False")))["done"] is True
        assert "choices" in body_for("/v1/chat/completions", "False")
        print("selftest ok")
        return 0
    open(LOG, "w").close()
    srv = HTTPServer(("127.0.0.1", port), H)
    print("stub on 127.0.0.1:%d, log %s" % (port, LOG), flush=True)
    try:
        srv.serve_forever()
    except KeyboardInterrupt:
        pass
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
