import assert from 'node:assert/strict';

const base = 'http://127.0.0.1:5080';
const email = 'browser@example.org';
const password = 'TestOnly!90210';
const cookies = new Map();

async function request(path, options = {}) {
  const response = await fetch(base + path, {
    redirect: 'manual',
    ...options,
    headers: { ...options.headers, cookie: [...cookies.values()].join('; ') }
  });
  for (const line of response.headers.getSetCookie()) {
    const pair = line.split(';')[0];
    cookies.set(pair.split('=')[0], pair);
  }
  return response;
}

async function token(page) {
  assert.equal(page.status, 200);
  const html = await page.text();
  assert.ok(html.includes('Whitehatone'));
  return html.match(/name="__RequestVerificationToken"[^>]+value="([^"]+)"/)[1];
}

function post(path, csrf, fields = {}) {
  return request(path, {
    method: 'POST',
    body: new URLSearchParams({ __RequestVerificationToken: csrf, ...fields })
  });
}

function redirected(response, path) {
  assert.equal(response.status, 302);
  assert.equal(new URL(response.headers.get('location'), base).pathname, path);
}

redirected(await request('/dashboard'), '/');
const registration = await request('/api/v1/auth/register', {
  method: 'POST', headers: { 'content-type': 'application/json' },
  body: JSON.stringify({ email, password, invite: process.env.Registration__Invite })
});
assert.equal(registration.status, 204);
const csrf = await token(await request('/'));
assert.equal((await post('/login', '', {email, password})).status, 400);
const failed = await post('/login', csrf, {email, password: 'WrongPassword!123'});
assert.match(await failed.text(), /email or password is incorrect/);
redirected(await request('/dashboard'), '/');
redirected(await post('/login', csrf, {email, password}), '/attendance');
redirected(await request('/'), '/attendance');
redirected(await request('/dashboard'), '/attendance');
assert.equal((await request('/dashboard/activity')).status, 404);
const attendance = await request('/attendance');
const attendanceHtml = await attendance.clone().text();
assert.ok(attendanceHtml.includes(email));
assert.ok(!attendanceHtml.includes('href="/dashboard"'));
assert.ok(!attendanceHtml.includes('href="/dashboard/activity"'));
assert.equal((await request('/api/v1/account/me')).status, 401);
redirected(await post('/logout', await token(attendance)), '/');
redirected(await request('/dashboard'), '/');
console.log('Login, employee landing page, cookie isolation and logout passed.');
