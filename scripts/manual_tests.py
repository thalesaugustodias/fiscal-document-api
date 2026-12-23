#!/usr/bin/env python3
"""Chama todos os endpoints de uma API em execução e grava requisições e respostas reais em docs/manual-tests.json.

Requer API e Worker no ar e banco vazio (docker compose --profile app down --volumes).
Uso: WRITER_KEY=... READER_KEY=... [BASE_URL=http://localhost:8080] python3 scripts/manual_tests.py
"""
import json
import os
import pathlib
import sys
import time
import urllib.error
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parent.parent
BASE = os.environ.get("BASE_URL", "http://localhost:8080")
KEYS = {"escrita": os.environ["WRITER_KEY"], "leitura": os.environ["READER_KEY"], "inválida": "chave-invalida", None: None}
DOCS = "/api/v1/documents"
UNKNOWN = "00000000-0000-0000-0000-000000000001"
results = []


def http(method, path, key, body=None, content_type=None, headers=None):
    request = urllib.request.Request(BASE + path, data=body, method=method, headers=headers or {})
    if KEYS[key]:
        request.add_header("X-Api-Key", KEYS[key])
    if content_type:
        request.add_header("Content-Type", content_type)
    try:
        response = urllib.request.urlopen(request, timeout=30)
    except urllib.error.HTTPError as error:
        response = error
    with response:
        return response.status, response.headers, response.read().decode()


def test(name, method, path, expected, key="leitura", body=None, file=None, replace=None, content=None, filename="documento.xml",
         headers=None, check=lambda data: True):
    """file: XML de samples/; replace: (trecho, substituto) aplicado a ele; content: conteúdo enviado diretamente; body: corpo JSON."""
    recorded = {"method": method, "path": path, "apiKey": key}
    if headers:
        recorded["headers"] = headers
    raw, content_type = None, None
    if body is not None:
        raw, content_type = json.dumps(body).encode(), "application/json"
        recorded["json"] = body
    elif file or content is not None:
        if file:
            content, filename = (ROOT / file).read_text(encoding="utf-8"), pathlib.Path(file).name
            if replace:
                assert content.count(replace[0]) == 1, "o trecho a substituir deve existir uma única vez"
                content = content.replace(*replace)
        recorded["multipart"] = {"field": "file", "filename": filename}
        if file:
            recorded["multipart"]["source"] = file
            if replace:
                recorded["multipart"]["replace"] = {"from": replace[0], "to": replace[1]}
        elif len(content) < 500:
            recorded["multipart"]["content"] = content
        else:
            recorded["multipart"]["content"] = f"<letra 'a' repetida {len(content)} vezes>"
        content_type = "multipart/form-data; boundary=manual-test"
        raw = (f'--manual-test\r\nContent-Disposition: form-data; name="file"; filename="{filename}"\r\n'
               f"Content-Type: application/xml\r\n\r\n{content}\r\n--manual-test--\r\n").encode()

    status, response_headers, text = http(method, path, key, raw, content_type, headers)
    is_json = "json" in (response_headers.get("Content-Type") or "")
    data = json.loads(text) if is_json else text
    passed = status == expected and bool(check(data))
    shown = data
    if path.endswith("/xml") and status == 200:
        shown = f"<XML original, {len(text.encode())} bytes>"
    elif "swagger" in path:
        shown = {"paths": sorted(data["paths"])} if is_json else "<página HTML>"
    results.append({
        "id": len(results) + 1, "name": name, "request": recorded, "expectedStatus": expected,
        "response": {"status": status, "body": shown or None}, "passed": passed})
    print(f"{'OK   ' if passed else 'FALHA'} {status} {method:6} {path[:70]:70} {name}")
    if not passed:
        print("      ", text[:500])
    return data


def code(expected):
    return lambda data: data.get("code") == expected


def wait_for_summary(document_id):
    for _ in range(60):
        if http("GET", f"{DOCS}/{document_id}/processing-summary", "leitura")[0] == 200:
            return
        time.sleep(0.5)
    sys.exit("O Worker não gerou o resumo; ele está em execução?")


if json.loads(http("GET", DOCS, "leitura")[2]).get("totalItems") != 0:
    sys.exit("Execute com o banco vazio, para que os resultados sejam reproduzíveis.")

# Operação
test("Processo ativo", "GET", "/health", 200, key=None)
test("Pronto para receber requisições", "GET", "/health/ready", 200, key=None, check=lambda d: d == "Healthy")
test("Contrato OpenAPI", "GET", "/swagger/v1/swagger.json", 200, key=None, check=lambda d: len(d["paths"]) == 4)
test("Interface do Swagger", "GET", "/swagger/index.html", 200, key=None)

# Autenticação e autorização
test("Sem chave de API", "GET", DOCS, 401, key=None)
test("Chave de API inválida", "GET", DOCS, 401, key="inválida")
test("Chave de leitura não pode enviar", "POST", DOCS, 403, file="samples/nfe.xml")

# POST
created = lambda kind: lambda d: d["type"] == kind and d["status"] == "Received" and not d["duplicate"]
nfe = test("Enviar NF-e", "POST", DOCS, 201, "escrita", file="samples/nfe.xml", check=created("NFE"))["id"]
cte = test("Enviar CT-e", "POST", DOCS, 201, "escrita", file="samples/cte.xml", check=created("CTE"))["id"]
nfse = test("Enviar NFS-e do Padrão Nacional", "POST", DOCS, 201, "escrita", file="samples/nfse-nacional.xml", check=created("NFSE"))["id"]
test("Reenviar a mesma NF-e devolve o documento existente", "POST", DOCS, 200, "escrita", file="samples/nfe.xml",
     check=lambda d: d["duplicate"] and d["id"] == nfe)
sample = (ROOT / "samples/nfe.xml").read_text(encoding="utf-8")
test("Mesma chave com valor total alterado para 9999.99", "POST", DOCS, 409, "escrita",
     file="samples/nfe.xml", replace=("<vNF>1250.50</vNF>", "<vNF>9999.99</vNF>"), check=code("divergent_content"))
test("XML malformado", "POST", DOCS, 400, "escrita", content="<NFe><infNFe>", check=code("invalid_xml"))
test("Ataque XXE", "POST", DOCS, 400, "escrita",
     content='<!DOCTYPE r [<!ENTITY x SYSTEM "file:///etc/passwd">]><r>&x;</r>',
     check=lambda d: d["code"] == "invalid_xml" and "root:" not in json.dumps(d))
test("Arquivo vazio", "POST", DOCS, 400, "escrita", content="", check=code("empty_file"))
test("XML que não é documento fiscal", "POST", DOCS, 422, "escrita", content="<pedido><id>1</id></pedido>", check=code("unsupported_layout"))
test("NFS-e ABRASF não é suportada", "POST", DOCS, 422, "escrita",
     content='<CompNfse xmlns="http://www.abrasf.org.br/nfse.xsd"/>', check=code("unsupported_layout"))
test("NF-e sem a natureza da operação (natOp)", "POST", DOCS, 422, "escrita",
     file="samples/nfe.xml", replace=("<natOp>Venda de mercadoria</natOp>", ""), check=code("invalid_document"))
test("NF-e com CNPJ do emitente inválido", "POST", DOCS, 422, "escrita",
     file="samples/nfe.xml", replace=("<CNPJ>11222333000181</CNPJ>", "<CNPJ>11222333000182</CNPJ>"), check=code("invalid_document"))
test("Extensão diferente de .xml", "POST", DOCS, 415, "escrita", content="conteúdo", filename="nota.pdf", check=code("unsupported_file"))
test("Corpo JSON em vez de multipart", "POST", DOCS, 415, "escrita", body={"xml": "<NFe/>"})
test("Arquivo acima de 2 MB", "POST", DOCS, 413, "escrita", content="a" * (2 * 1024 * 1024 + 1), check=code("file_too_large"))

for document in (nfe, cte, nfse):
    wait_for_summary(document)

# GET por id e resumo
completed = lambda kind: lambda d: d["details"]["kind"] == kind and d["status"] == "Completed"
test("Detalhes da NF-e", "GET", f"{DOCS}/{nfe}", 200, check=completed("NFE"))
test("Detalhes do CT-e", "GET", f"{DOCS}/{cte}", 200, check=completed("CTE"))
test("Detalhes da NFS-e, com o CPF do tomador mascarado", "GET", f"{DOCS}/{nfse}", 200,
     check=lambda d: completed("NFSE")(d) and d["recipient"] == {"taxIdKind": "CPF", "taxId": "***.456.789-**", "name": None})
test("Documento inexistente", "GET", f"{DOCS}/{UNKNOWN}", 404, check=code("document_not_found"))
test("Identificador que não é UUID", "GET", f"{DOCS}/abc", 404)
test("Correlation id informado pelo cliente", "GET", f"{DOCS}/{UNKNOWN}", 404, headers={"X-Correlation-Id": "teste-manual-1"},
     check=lambda d: d["correlationId"] == "teste-manual-1")
for label, document, start in (("da NF-e", nfe, "NF-e nº 1001"), ("do CT-e", cte, "CT-e nº 2001"), ("da NFS-e", nfse, "NFS-e nº 3001")):
    test(f"Resumo {label} gerado pelo consumidor", "GET", f"{DOCS}/{document}/processing-summary", 200,
         check=lambda d, start=start: d["text"].startswith(start) and d["result"] == "Success")
test("Resumo de documento inexistente", "GET", f"{DOCS}/{UNKNOWN}/processing-summary", 404, check=code("document_not_found"))

# Listagem
total = lambda expected: lambda d: d["totalItems"] == expected
ids = lambda *expected: lambda d: [i["id"] for i in d["items"]] == list(expected)
test("Listar com os valores padrão", "GET", DOCS, 200, check=lambda d: total(3)(d) and d["page"] == 1 and d["pageSize"] == 20)
test("Segunda página de tamanho 2", "GET", f"{DOCS}?page=2&pageSize=2", 200, check=lambda d: len(d["items"]) == 1 and d["totalPages"] == 2)
test("Filtrar por tipo", "GET", f"{DOCS}?type=CTE", 200, check=ids(cte))
test("Filtrar por UF", "GET", f"{DOCS}?uf=PR", 200, check=ids(cte))
test("Filtrar por período de emissão", "GET", f"{DOCS}?issuedFrom=2026-11-10&issuedTo=2026-11-10", 200, check=ids(nfe))
test("Filtrar por CNPJ com máscara (emitente ou destinatário)", "GET", f"{DOCS}?cnpj=11.222.333%2F0001-81", 200, check=total(3))
test("Filtrar por CNPJ alfanumérico", "GET", f"{DOCS}?cnpj=12ABC34501DE35", 200, check=ids(nfe))
test("Filtrar por status", "GET", f"{DOCS}?status=Completed", 200, check=total(3))
test("Combinar filtros", "GET", f"{DOCS}?uf=SP&type=NFSE&status=Completed&issuedFrom=2026-11-01", 200, check=ids(nfse))
test("Ordenar por valor crescente", "GET", f"{DOCS}?sortBy=totalAmount&sortDirection=asc", 200, check=ids(nfse, cte, nfe))
test("Filtro sem resultados", "GET", f"{DOCS}?uf=RJ", 200, check=total(0))
test("Vários filtros inválidos", "GET", f"{DOCS}?page=0&pageSize=101&uf=XX&cnpj=123&type=ABC", 400,
     check=lambda d: set(d["errors"]) == {"page", "pageSize", "uf", "cnpj", "type"})

# PUT
note = {"notes": "Conferido pelo financeiro", "internalReference": "PED-2026-001", "version": 1}
test("Chave de leitura não pode atualizar", "PUT", f"{DOCS}/{nfe}", 403, body=note)
test("Atualizar anotações", "PUT", f"{DOCS}/{nfe}", 200, "escrita", body=note,
     check=lambda d: d["version"] == 2 and d["notes"] == note["notes"] and d["totalAmount"] == 1250.5)
test("A atualização foi persistida", "GET", f"{DOCS}/{nfe}", 200, check=lambda d: d["internalReference"] == "PED-2026-001")
test("Atualizar com versão desatualizada", "PUT", f"{DOCS}/{nfe}", 409, "escrita", body=note, check=code("version_conflict"))
test("Tentar alterar um dado fiscal", "PUT", f"{DOCS}/{nfe}", 400, "escrita", body={**note, "version": 2, "totalAmount": 1},
     check=code("invalid_request"))
test("Corpo incompleto", "PUT", f"{DOCS}/{nfe}", 400, "escrita", body={"notes": "x"}, check=code("invalid_request"))
test("Referência interna acima de 60 caracteres", "PUT", f"{DOCS}/{nfe}", 422, "escrita",
     body={"notes": None, "internalReference": "A" * 61, "version": 2}, check=code("invalid_document"))
test("Atualizar documento inexistente", "PUT", f"{DOCS}/{UNKNOWN}", 404, "escrita", body=note, check=code("document_not_found"))

# XML original
test("Baixar o XML original", "GET", f"{DOCS}/{nfe}/xml", 200, "escrita", check=lambda d: d == sample)
test("Chave de leitura não pode baixar o XML", "GET", f"{DOCS}/{nfe}/xml", 403)
test("XML de documento inexistente", "GET", f"{DOCS}/{UNKNOWN}/xml", 404, "escrita", check=code("document_not_found"))

# DELETE
test("Chave de leitura não pode excluir", "DELETE", f"{DOCS}/{cte}", 403)
test("Excluir o CT-e", "DELETE", f"{DOCS}/{cte}", 204, "escrita")
test("Documento excluído não é encontrado", "GET", f"{DOCS}/{cte}", 404, check=code("document_not_found"))
test("Resumo do excluído não é encontrado", "GET", f"{DOCS}/{cte}/processing-summary", 404, check=code("document_not_found"))
test("Excluído não aparece na listagem", "GET", DOCS, 200, check=total(2))
test("Excluir novamente", "DELETE", f"{DOCS}/{cte}", 404, "escrita", check=code("document_not_found"))
test("Reenviar um documento excluído", "POST", DOCS, 409, "escrita", file="samples/cte.xml", check=code("document_deleted"))

passed = sum(r["passed"] for r in results)
report = {
    "description": "Requisições enviadas a uma API e um Worker em execução, com as respostas recebidas. "
                   "Gerado por scripts/manual_tests.py. As chaves de API aparecem só pelo nome do perfil.",
    "executedAt": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
    "total": len(results), "passed": passed, "failed": len(results) - passed, "tests": results}
(ROOT / "docs" / "manual-tests.json").write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
print(f"\n{passed} de {len(results)} testes passaram.")
sys.exit(passed != len(results))
