// Teste de carga com k6. Uso:
//   k6 run -e API_KEY=<chave de escrita> [-e BASE_URL=http://localhost:8080] [-e VUS=20] [-e DURATION=30s] load/documents.js
import http from 'k6/http';
import { check } from 'k6';

const baseUrl = __ENV.BASE_URL || 'http://localhost:8080';
const headers = { 'X-Api-Key': __ENV.API_KEY };
const vus = Number(__ENV.VUS || 20);
const duration = __ENV.DURATION || '30s';
const template = open('../samples/nfe.xml');
const originalKey = template.match(/Id="NFe([0-9A-Z]{44})"/)[1];

const scenario = (exec) => ({ executor: 'constant-vus', vus: Math.max(1, Math.floor(vus / 4)), duration, exec });

export const options = {
  scenarios: {
    upload: scenario('upload'),
    duplicate: scenario('duplicate'),
    read: scenario('read'),
    list: scenario('list'),
  },
  summaryTrendStats: ['avg', 'med', 'p(95)', 'p(99)', 'max'],
  thresholds: {
    checks: ['rate>0.99'],
    // Limites folgados: detectam regressões graves sem depender da máquina.
    'http_req_duration{scenario:upload}': ['p(95)<1000'],
    'http_req_duration{scenario:duplicate}': ['p(95)<1000'],
    'http_req_duration{scenario:read}': ['p(95)<500'],
    'http_req_duration{scenario:list}': ['p(95)<1000'],
  },
};

function checkDigit(body) {
  let sum = 0;
  for (let i = 0; i < body.length; i++) {
    sum += (body.charCodeAt(body.length - 1 - i) - 48) * ((i % 8) + 2);
  }
  const digit = 11 - (sum % 11);
  return digit >= 10 ? 0 : digit;
}

function nfe(number) {
  const body = originalKey.slice(0, 25) + String(number).padStart(9, '0') + originalKey.slice(34, 43);
  return template.split(originalKey).join(body + checkDigit(body)).replace('<nNF>1001<', `<nNF>${number}<`);
}

function send(xml) {
  return http.post(`${baseUrl}/api/v1/documents`, { file: http.file(xml, 'nfe.xml', 'application/xml') }, { headers });
}

export function setup() {
  // Faixa sorteada por execução, para repetir o teste sobre o mesmo banco.
  const base = Math.floor(Math.random() * 900) * 1000000 + 1000000;
  const response = send(nfe(base));
  if (response.status !== 201) {
    throw new Error(`Falha ao preparar o teste: HTTP ${response.status}`);
  }
  return { base, id: response.json('id') };
}

export function upload({ base }) {
  check(send(nfe(base + __VU * 10000 + __ITER + 1)), { 'upload criado': (r) => r.status === 201 });
}

export function duplicate({ base }) {
  check(send(nfe(base)), { 'duplicado reconhecido': (r) => r.status === 200 && r.json('duplicate') === true });
}

export function read({ id }) {
  check(http.get(`${baseUrl}/api/v1/documents/${id}`, { headers, tags: { name: 'GET /documents/{id}' } }), { 'consulta ok': (r) => r.status === 200 });
}

export function list() {
  const query = 'issuedFrom=2026-11-01&issuedTo=2026-11-30&uf=SP&type=NFE&cnpj=11222333000181&pageSize=20';
  check(http.get(`${baseUrl}/api/v1/documents?${query}`, { headers }), { 'listagem ok': (r) => r.status === 200 && r.json('items').length > 0 });
}
