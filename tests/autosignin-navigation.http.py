"""Local document-navigation regression. Does not follow redirects or contact Identity."""
import http.client

def request(path='/', **headers):
    client = http.client.HTTPConnection('127.0.0.1', 5169, timeout=10)
    client.request('GET', path, headers={'Accept': 'text/html', **headers})
    response = client.getresponse()
    result = response.status, dict(response.getheaders()), response.read()
    client.close()
    return result

legacy = '__Secure-Sufficit.Telephony.Panel.SignIn'
marker = '__Host-Sufficit.Telephony.Panel.SignIn'
for cookie in ['', legacy+'=1', marker+'=1', '__Host-Sufficit.Telephony.Panel=expired; '+legacy+'=1']:
    status, headers, _ = request('/board?contextid=abc', Cookie=cookie)
    assert status == 302 and headers['Location'].startswith('/login?'), (status, headers.get('Location'))
    assert 'automatic=1' in headers['Location'] and 'contextid%3Dabc' in headers['Location']
    assert marker not in headers.get('Set-Cookie', ''), 'Pending navigation must not write a completion marker'
for _ in range(2):
    status, headers, _ = request(Cookie=legacy+'=1')
    assert status == 302 and 'login=failed' not in headers['Location'], 'Repeated pending navigation must not fail'
status, headers, _ = request(Cookie=marker+'=completed')
assert status == 302 and headers['Location'] == '/?login=failed', 'Actual completed-login loop remains bounded'
for key, value in [('Sec-Purpose', 'prefetch;prerender'), ('Purpose', 'prefetch'), ('X-Purpose', 'prerender')]:
    status, headers, _ = request(**{key:value})
    assert status == 200 and 'Location' not in headers, 'Speculation must not start Identity authentication'
for path in ['/?signedout=1', '/?login=failed', '/?login=denied']:
    status, headers, _ = request(path)
    assert status == 200 and 'Location' not in headers, 'Explicit outcomes/logout remain visible without loops'

context = '11111111-1111-7111-8111-111111111111'
embedded = f'/board?embed=hermes&contextid={context}'
status, headers, _ = request(embedded, **{'Sec-Fetch-Dest': 'iframe'})
assert status == 200 and 'Location' not in headers
assert 'X-Frame-Options' not in headers
def directives(headers):
    parts = [d.split() for d in headers.get('Content-Security-Policy', '').split(';') if d.strip()]
    return {d[0]: set(d[1:]) for d in parts}

policy = directives(headers)
assert policy['frame-ancestors'] == {
    'https://chatwoot.sufficit.com.br', 'https://chat.sufficit.com.br',
    'https://hermes.sufficit.com.br', 'https://eveo-chatwoot.sufficit.com.br',
}
# The embed relaxes framing only; scripts stay restricted to the panel itself.
assert policy['script-src'] == {"'self'"} and policy['object-src'] == {"'none'"}, policy
for path in (
    f'/board?contextid={context}', '/board?embed=hermes',
    '/board?embed=hermes&contextid=invalid', f'{embedded}&contextid={context}',
    '/board?embed=hermes&contextid=00000000-0000-0000-0000-000000000000',
    embedded.replace('/board', '/'),
):
    status, headers, _ = request(path, **{'Sec-Fetch-Dest': 'iframe'})
    assert headers.get('X-Frame-Options') == 'DENY', path
    assert directives(headers)['frame-ancestors'] == {"'none'"}, path

# Every page carries a policy: no inline or third-party script, no framing.
status, headers, _ = request('/?signedout=1')
policy = directives(headers)
assert policy['script-src'] == {"'self'"} and policy['frame-ancestors'] == {"'none'"}, policy
assert policy['default-src'] == {"'self'"} and policy['base-uri'] == {"'self'"}, policy
status, headers, _ = request('/display')
assert status == 200 and directives(headers)['script-src'] == {"'self'", "'unsafe-inline'"}, 'Pairing screen keeps its inline poll'

# Anonymous API requests must work offline, without starting an OIDC challenge.
for endpoint in ('/api/pbx-nodes', '/api/fleet'):
    for path, request_headers in (
        (endpoint, {'Accept': 'application/json'}),
        (embedded.replace('/board', endpoint), {'Sec-Fetch-Dest': 'iframe'}),
        (endpoint, {'Cookie': '__Host-Sufficit.Telephony.Panel=expired'}),
    ):
        status, headers, _ = request(path, **request_headers)
        assert status == 401, (path, status)
        assert 'Location' not in headers and 'Set-Cookie' not in headers, path
        assert headers.get('X-Frame-Options') == 'DENY', path
        assert directives(headers)['frame-ancestors'] == {"'none'"}, path

print('PASS: sign-in navigation, scoped Hermes iframe headers and anonymous API denial')
