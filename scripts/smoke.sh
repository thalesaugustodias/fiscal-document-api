#!/usr/bin/env bash
# Envia os três exemplos para uma API em execução e confirma que o Worker gerou os resumos.
# Uso: BASE_URL=http://localhost:8080 API_KEY=<chave de escrita> scripts/smoke.sh
set -euo pipefail

base_url="${BASE_URL:-http://localhost:8080}"
api_key="${API_KEY:?informe API_KEY com a chave de escrita}"
samples="$(cd "$(dirname "$0")/../samples" && pwd)"

echo "Aguardando ${base_url}/health/ready"
for attempt in $(seq 1 60); do
  curl -fsS -o /dev/null "${base_url}/health/ready" 2>/dev/null && break
  [[ "$attempt" == 60 ]] && { echo "A API não ficou pronta"; exit 1; }
  sleep 2
done

for file in nfe cte nfse-nacional; do
  response="$(curl -fsS -H "X-Api-Key: ${api_key}" -F "file=@${samples}/${file}.xml;type=application/xml" "${base_url}/api/v1/documents")"
  id="$(sed -E 's/.*"id":"([0-9a-f-]+)".*/\1/' <<<"$response")"
  for attempt in $(seq 1 30); do
    if summary="$(curl -fsS -H "X-Api-Key: ${api_key}" "${base_url}/api/v1/documents/${id}/processing-summary" 2>/dev/null)"; then
      echo "OK ${file}: ${summary}"
      break
    fi
    [[ "$attempt" == 30 ]] && { echo "Resumo de ${file} não foi gerado"; exit 1; }
    sleep 1
  done
done
