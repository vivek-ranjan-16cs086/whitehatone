import React, { useEffect, useRef, useState } from 'react';
import { Pressable, SafeAreaView, ScrollView, StyleSheet, Text, TextInput } from 'react-native';
import * as ImagePicker from 'expo-image-picker';
import * as Location from 'expo-location';
import * as Crypto from 'expo-crypto';
import { File } from 'expo-file-system';

const origin = process.env.EXPO_PUBLIC_API_ORIGIN?.replace(/\/$/, '');

function Button({ title, disabled, onPress, tone = 'primary' }) {
  return <Pressable
    accessibilityRole="button"
    accessibilityState={{ disabled: !!disabled }}
    disabled={disabled}
    onPress={onPress}
    style={({ pressed }) => [styles.button, tone === 'punch' && styles.punchButton,
      tone === 'secondary' && styles.secondaryButton, (pressed || disabled) && styles.dimmed]}>
    <Text style={[styles.buttonText, tone === 'secondary' && styles.secondaryText]}>{title}</Text>
  </Pressable>;
}

export default function App() {
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [token, setToken] = useState('');
  const [message, setMessage] = useState('');
  const [busy, setBusy] = useState(false);
  const [registered, setRegistered] = useState(false);
  const [retryUntil, setRetryUntil] = useState(0);
  const [retrySeconds, setRetrySeconds] = useState(0);
  const [step, setStep] = useState(0);
  const ticket = useRef('');
  const poses = ['Face forward', 'Turn gently to either side', 'Turn to the opposite side', 'Return to the center and face forward', 'Hold still'];
  const pending = useRef(null);
  const lock = useRef(false);

  function startCooldown(seconds) {
    setRetryUntil(seconds > 0 ? Date.now() + seconds * 1000 : 0);
    setRetrySeconds(Math.max(0, seconds));
  }

  useEffect(() => {
    if (!retryUntil) return;
    const update = () => {
      const remaining = Math.max(0, Math.ceil((retryUntil - Date.now()) / 1000));
      setRetrySeconds(remaining);
      if (remaining === 0) setRetryUntil(0);
    };
    update();
    const timer = setInterval(update, 1000);
    return () => clearInterval(timer);
  }, [retryUntil]);

  async function run(action) {
    if (lock.current) return;
    lock.current = true;
    setBusy(true);
    setMessage('');
    try { await action(); }
    catch (error) { setMessage(error.message); }
    finally { lock.current = false; setBusy(false); }
  }

  async function post(path, body, session = token) {
    if (!origin?.startsWith('https://')) throw new Error('Configure the HTTPS attendance server.');
    const multipart = body instanceof FormData;
    const headers = multipart ? {} : { 'Content-Type': 'application/json' };
    if (session) headers.Authorization = 'Bearer ' + session;
    const response = await fetch(origin + '/api/v1/' + path, {
      method: body === undefined ? 'GET' : 'POST', headers, body: multipart ? body : JSON.stringify(body)
    });
    if (response.status === 401) {
      pending.current = null;
      setToken('');
      throw new Error('Sign in with your employee email and password.');
    }
    const data = await response.json().catch(() => ({}));
    if (response.status === 429 && data.retryAfterSeconds > 0) startCooldown(data.retryAfterSeconds);
    if (!response.ok) throw new Error(data.message || data.detail || data.title || 'Attendance server unavailable.');
    return data;
  }

  async function login() {
    const data = await post('auth/login', { email: email.trim(), password });
    if (!data.accessToken) throw new Error('The server did not return a session.');
    setPassword('');
    const profile = await post('attendance/me', undefined, data.accessToken);
    startCooldown(profile.retryAfterSeconds || 0);
    setRegistered(profile.faceRequired);
    setStep(0);
    ticket.current = '';
    setToken(data.accessToken);
  }

  async function enroll() {
    if (!(await ImagePicker.requestCameraPermissionsAsync()).granted) throw new Error('Camera permission is required.');
    const capture = await ImagePicker.launchCameraAsync({ cameraType: ImagePicker.CameraType.front,
      mediaTypes: ['images'], base64: true, quality: 0.25 });
    if (capture.canceled) return;
    const photo = capture.assets[0];
    try {
      if (!photo.base64 || photo.base64.length > 699052) throw new Error('Retake a smaller camera frame.');
      const frame = new FormData();
      frame.append('frame', photo.base64);
      frame.append('step', String(step));
      frame.append('ticket', ticket.current);
      const result = await post('attendance/me/enrollment/frames', frame);
      if (!result.accepted) { setMessage(result.message || poses[step]); return; }
      ticket.current = result.ticket;
      if (step < poses.length - 1) { setStep(step + 1); return; }
      const enrollment = new FormData();
      enrollment.append('faceImage', photo.base64);
      enrollment.append('captureTicket', result.ticket);
      enrollment.append('consent', 'true');
      await post('attendance/me/enrollment', enrollment);
      setRegistered(true);
      setMessage('Face registered.');
    } catch (error) {
      ticket.current = '';
      setStep(0);
      throw error;
    } finally {
      const file = new File(photo.uri);
      if (file.exists) file.delete();
    }
  }

  async function punch(checkIn) {
    if (retryUntil > Date.now()) return;
    if (!(await Location.requestForegroundPermissionsAsync()).granted ||
        !(await ImagePicker.requestCameraPermissionsAsync()).granted)
      throw new Error('Camera and location access are required for a punch.');
    if (pending.current?.checkIn !== checkIn)
      pending.current = { checkIn, requestId: Crypto.randomUUID(), ticket: null };
    const capture = await ImagePicker.launchCameraAsync({
      cameraType: ImagePicker.CameraType.front, mediaTypes: ['images'], base64: true, quality: 0.25
    });
    if (capture.canceled) return;
    const photo = capture.assets[0];
    try {
      if (!photo.base64 || photo.base64.length > 699052)
        throw new Error('Retake a smaller camera frame.');
      const { requestId, ticket } = pending.current;
      const result = await post('attendance/me/punch-frames', { requestId, checkIn, ticket, frame: photo.base64 });
      pending.current.ticket = result.ticket || ticket;
      if (!result.ready) {
        setMessage(`Live check ${result.step} of 4. ${result.message} Tap the attendance button to capture the next pose.`);
        return;
      }
      const { coords } = await Location.getCurrentPositionAsync({ accuracy: Location.Accuracy.High });
      await post('attendance/me/punches', {
        requestId, checkIn, latitude: coords.latitude, longitude: coords.longitude,
        faceImage: photo.base64, captureTicket: result.ticket
      });
      pending.current = null;
      setMessage(checkIn ? 'Checked in.' : 'Checked out.');
    } catch (error) {
      if (pending.current) pending.current.ticket = null;
      throw error;
    } finally {
      const file = new File(photo.uri);
      if (file.exists) file.delete();
    }
  }

  return <SafeAreaView style={styles.page}><ScrollView contentContainerStyle={styles.form} keyboardShouldPersistTaps="handled">
    <Text style={styles.heading}>WhitehatOne attendance</Text>
    {token ? <>
      {registered ? <>
      <Button tone="punch" disabled={busy || retrySeconds > 0} title="Clock in" onPress={() => run(() => punch(true))} />
      <Button tone="secondary" disabled={busy || retrySeconds > 0} title="Clock out" onPress={() => run(() => punch(false))} />
      {retrySeconds > 0 && <Text accessibilityLiveRegion="polite">Try again in {Math.floor(retrySeconds / 60)}:{String(retrySeconds % 60).padStart(2, '0')}</Text>}
      </> : <>
        <Text>Register your face for attendance. Step {step + 1} of 5. {poses[step]}.</Text>
        <Button disabled={busy} title={step === 0 ? 'I consent to face enrollment. Open camera' : 'Capture pose'} onPress={() => run(enroll)} />
      </>}
      <Button tone="secondary" disabled={busy} title="Sign out" onPress={() => { setToken(''); pending.current = null; setMessage(''); startCooldown(0); }} />
    </> : <>
      <TextInput style={styles.input} accessibilityLabel="Employee email" placeholder="Employee email" autoCapitalize="none" keyboardType="email-address" value={email} onChangeText={setEmail} />
      <TextInput style={styles.input} accessibilityLabel="Password" placeholder="Password" secureTextEntry value={password} onChangeText={setPassword} />
      <Button disabled={busy} title="Sign in" onPress={() => run(login)} />
    </>}
    <Text accessibilityLiveRegion="polite">{busy ? 'Working…' : message}</Text>
  </ScrollView></SafeAreaView>;
}

const styles = StyleSheet.create({
  page: { flex: 1, backgroundColor: '#f2f3fc' },
  form: { margin: 16, padding: 20, gap: 16, backgroundColor: '#fff', borderRadius: 10, borderWidth: 1, borderColor: '#e3e5ef', elevation: 2 },
  heading: { fontSize: 24, fontWeight: '700', color: '#20212b' },
  input: { borderRadius: 8, borderWidth: 1, borderColor: '#e3e5ef', color: '#20212b', padding: 12, minHeight: 48 },
  button: { backgroundColor: '#28369d', borderRadius: 8, minHeight: 48, alignItems: 'center', justifyContent: 'center', padding: 12 },
  punchButton: { backgroundColor: '#4a873e', borderRadius: 16 },
  secondaryButton: { backgroundColor: '#f2f3fc', borderWidth: 1, borderColor: '#e3e5ef' },
  buttonText: { color: '#fff', fontSize: 16, fontWeight: '700', textAlign: 'center' },
  secondaryText: { color: '#28369d' },
  dimmed: { opacity: 0.55 }
});
