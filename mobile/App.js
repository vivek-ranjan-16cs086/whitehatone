import React, { useEffect, useRef, useState } from 'react';
import { Modal, Pressable, SafeAreaView, ScrollView, StyleSheet, Text, TextInput, View } from 'react-native';
import * as ImagePicker from 'expo-image-picker';
import { Camera, CameraView } from 'expo-camera';
import * as Location from 'expo-location';
import * as Crypto from 'expo-crypto';
import { File } from 'expo-file-system';

const origin = process.env.EXPO_PUBLIC_API_ORIGIN?.replace(/\/$/, '');
const delay = milliseconds => new Promise(resolve => setTimeout(resolve, milliseconds));
const speakPrompt = () => Promise.resolve();

function Button({ title, disabled, onPress, tone = 'primary' }) {
  return <Pressable
    accessibilityRole="button"
    accessibilityState={{ disabled: !!disabled }}
    disabled={disabled}
    onPress={onPress}
    style={({ pressed }) => [styles.button, tone === 'punch' && styles.punchButton,
      tone === 'secondary' && styles.secondaryButton, (pressed || disabled) && styles.dimmed]}>
    <Text style={[styles.buttonText, tone === 'punch' && styles.punchText, tone === 'secondary' && styles.secondaryText]}>{title}</Text>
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
  const [cameraVisible, setCameraVisible] = useState(false);
  const [cameraPrompt, setCameraPrompt] = useState('');
  const [cameraResult, setCameraResult] = useState(null);
  const [pictureSize, setPictureSize] = useState(undefined);
  const camera = useRef(null);
  const cameraSession = useRef(null);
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
    if (pending.current?.checkIn !== checkIn)
      pending.current = { checkIn, requestId: Crypto.randomUUID(), ticket: null };
    const { requestId } = pending.current;
    setMessage('Checking attendance time.');
    await post('attendance/me/punch-time', {requestId, checkIn});
    setMessage('Checking office location.');
    if (!(await Location.requestForegroundPermissionsAsync()).granted) throw new Error('Location access is required for a punch.');
    const { coords } = await Location.getCurrentPositionAsync({ accuracy: Location.Accuracy.High });
    await post('attendance/me/punch-location', {latitude:coords.latitude, longitude:coords.longitude});
    if (!(await Camera.requestCameraPermissionsAsync()).granted) throw new Error('Camera access is required for a punch.');
    const session = { cancelled: false, ready: null, submitting: false };
    const cameraReady = new Promise(resolve => { session.ready = resolve; });
    cameraSession.current = session;
    setCameraPrompt('Face verification. Look straight at the camera.');
    setCameraResult(null);
    setPictureSize(undefined);
    setCameraVisible(true);
    try {
      const ready = await Promise.race([cameraReady, delay(12000).then(() => false)]);
      if (session.cancelled) return;
      if (!ready || !camera.current) throw new Error('The camera could not start. Try again.');
      const sizes = await camera.current.getAvailablePictureSizesAsync();
      if (session.cancelled) return;
      const smallSizes = sizes.map(size => ({size, dimensions:size.split('x').map(Number)}))
        .filter(({dimensions}) => dimensions.length === 2 && Math.min(...dimensions) >= 480)
        .sort((a,b) => a.dimensions[0] * a.dimensions[1] - b.dimensions[0] * b.dimensions[1]);
      if (smallSizes.length) { setPictureSize(smallSizes[0].size); await delay(500); }
      if (session.cancelled) return;
      void speakPrompt('Look straight at the camera.');
      let lastSpokenAction = 'match';
      let matchedAnnounced = false;
      const deadline = Date.now() + 135000;
      while (!session.cancelled && Date.now() < deadline) {
        await delay(160);
        if (session.cancelled) return;
        const photo = await camera.current.takePictureAsync({base64:true, quality:0.25, shutterSound:false});
        try {
          if (session.cancelled) return;
          if (!photo?.base64 || photo.base64.length > 699052) throw new Error('Camera frame is too large. Try again.');
          const ticket = pending.current.ticket;
          const result = await post('attendance/me/punch-frames', { requestId, checkIn, ticket, frame: photo.base64 });
          if (session.cancelled) return;
          pending.current.ticket = result.ticket || ticket;
          const progress = result.action === 'match' || !result.totalSteps ? 'Face verification'
            : result.action === 'finish' || result.ready ? 'Finishing live check' : `Live check ${result.step} of ${result.totalSteps}`;
          setCameraPrompt(`${progress}. ${result.message}`);
          if (!result.ready && result.face === true && result.action !== lastSpokenAction) {
            const action = result.action;
            lastSpokenAction = action;
            const prompts = {
              left:'Turn your head slightly left.',
              right:'Turn your head slightly right.',
              straight:'Look straight at the camera.',
              finish:'Look straight briefly to finish verification.'
            };
            const prefix = matchedAnnounced ? '' : 'Face matched. Now verifying liveness and anti-spoofing. ';
            matchedAnnounced = true;
            if (prompts[action] && !session.cancelled && lastSpokenAction === action)
              void speakPrompt(prefix + prompts[action]);
          }
          if (!result.ready) continue;
          session.submitting = true;
          const width = photo.width || 0;
          const height = photo.height || 0;
          setCameraPrompt(`Scanning capture · 2s · ${width}×${height} · 8-bit JPEG`);
          await delay(1000);
          if (session.cancelled) return;
          setCameraPrompt(`Scanning capture · 1s · ${width}×${height} · 8-bit JPEG`);
          await delay(1000);
          if (session.cancelled) return;
          if (width <= 0 || height <= 0) throw new Error('The capture dimensions could not be verified.');
          setCameraPrompt(`Capture approved · ${width}×${height} · 8-bit JPEG`);
          await post('attendance/me/punches', { requestId, checkIn, latitude:coords.latitude, longitude:coords.longitude,
            faceImage:photo.base64, captureTicket:result.ticket });
          pending.current = null;
          setCameraResult('passed');
          setCameraPrompt(checkIn ? 'Clocked in successfully.' : 'Clocked out successfully.');
          setMessage(checkIn ? 'Clocked in successfully.' : 'Clocked out successfully.');
          await Promise.all([delay(2300), speakPrompt(checkIn ? 'Liveness verified. Clocked in successfully.' : 'Liveness verified. Clocked out successfully.')]);
          return;
        } finally {
          if (photo?.uri) { const file = new File(photo.uri); if (file.exists) file.delete(); }
        }
      }
      if (!session.cancelled) throw new Error('Live capture timed out. Please try again.');
    } catch (error) {
      if (pending.current) pending.current.ticket = null;
      if (session.cancelled) return;
      setCameraResult('failed');
      setCameraPrompt(error.message);
      await Promise.all([delay(2300), speakPrompt('Verification failed. Please try again.')]);
      throw error;
    } finally {
      if (pending.current) pending.current.ticket = null;
      cameraSession.current = null;
      setCameraVisible(false);
    }
  }

  function cancelPunch() {
    const session = cameraSession.current;
    if (!session || session.submitting) return;
    session.cancelled = true;
    session.ready?.(false);
    setCameraVisible(false);
    setMessage('Capture cancelled.');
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
    <Text accessibilityLiveRegion="polite">{message || (busy ? 'Working…' : '')}</Text>
  </ScrollView>
    <Modal visible={cameraVisible} animationType="fade" presentationStyle="fullScreen" onRequestClose={cancelPunch}>
      <View style={styles.cameraPage}>
        {!cameraResult && <CameraView ref={camera} style={StyleSheet.absoluteFill} facing="front" pictureSize={pictureSize}
          onCameraReady={() => cameraSession.current?.ready?.(true)} onMountError={() => cameraSession.current?.ready?.(false)} />}
        {!cameraResult && <View pointerEvents="none" style={styles.faceGuide} />}
        {cameraResult && <View style={styles.resultArea}><View style={[styles.resultCircle, cameraResult === 'failed' && styles.failedCircle]}><Text style={styles.resultSymbol}>{cameraResult === 'passed' ? '✓' : '×'}</Text></View></View>}
        <View style={styles.cameraFooter}><Text style={styles.cameraPrompt} accessibilityLiveRegion="polite">{cameraPrompt}</Text>
          {!cameraResult && <Button title="Cancel" tone="secondary" onPress={cancelPunch} />}</View>
      </View>
    </Modal>
  </SafeAreaView>;
}

const styles = StyleSheet.create({
  page: { flex: 1, backgroundColor: '#f4f5fc' },
  form: { margin: 16, padding: 20, gap: 16, backgroundColor: '#fff', borderRadius: 0, borderWidth: 1, borderColor: '#e3e5ef', elevation: 2 },
  heading: { fontSize: 24, fontWeight: '700', color: '#4052b6' },
  input: { borderRadius: 0, borderWidth: 1, borderColor: '#e3e5ef', color: '#20212b', padding: 12, minHeight: 48 },
  button: { backgroundColor: '#ffd200', borderRadius: 0, minHeight: 48, alignItems: 'center', justifyContent: 'center', padding: 12 },
  punchButton: { backgroundColor: '#4a873e' },
  secondaryButton: { backgroundColor: '#f4f5fc', borderWidth: 1, borderColor: '#e3e5ef' },
  buttonText: { color: '#180145', fontSize: 16, fontWeight: '700', textAlign: 'center' },
  punchText: { color: '#fff' },
  secondaryText: { color: '#4052b6' },
  dimmed: { opacity: 0.55 },
  cameraPage: { flex: 1, backgroundColor: '#090b0e', alignItems: 'center', justifyContent: 'center' },
  faceGuide: { width: '76%', height: '54%', borderWidth: 3, borderStyle: 'dashed', borderColor: '#68ad5c', borderRadius: 240 },
  cameraFooter: { position: 'absolute', left: 0, right: 0, bottom: 0, padding: 24, gap: 12, backgroundColor: '#090b0ed9' },
  cameraPrompt: { color: '#fff', fontSize: 18, fontWeight: '600', textAlign: 'center' },
  resultArea: { flex: 1, justifyContent: 'center', alignItems: 'center' },
  resultCircle: { width: 110, height: 110, borderRadius: 55, backgroundColor: '#55a969', alignItems: 'center', justifyContent: 'center' },
  failedCircle: { backgroundColor: '#c94040' },
  resultSymbol: { color: '#fff', fontSize: 65, fontWeight: '700' }
});
