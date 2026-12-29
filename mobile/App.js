import React, { useEffect, useRef, useState } from 'react';
import { Alert, Animated, Easing, Image, Modal, Pressable, SafeAreaView, ScrollView, StyleSheet, Text, TextInput, useWindowDimensions, View } from 'react-native';
import * as ImagePicker from 'expo-image-picker';
import { Camera, CameraView } from 'expo-camera';
import * as Location from 'expo-location';
import * as Crypto from 'expo-crypto';
import { File } from 'expo-file-system';

const origin = process.env.EXPO_PUBLIC_API_ORIGIN?.replace(/\/$/, '');
const delay = milliseconds => new Promise(resolve => setTimeout(resolve, milliseconds));
const scanTime = 3500;

async function locate() {
  const position = await Promise.race([Location.getCurrentPositionAsync({ accuracy: Location.Accuracy.High }), delay(15000)]);
  if (!position) throw new Error('Location lookup timed out. Please try again.');
  return position.coords;
}

function Button({ title, disabled, onPress, tone = 'primary' }) {
  return <Pressable
    accessibilityRole="button"
    accessibilityState={{ disabled: !!disabled }}
    disabled={disabled}
    onPress={onPress}
    style={({ pressed }) => [styles.button, tone === 'punch' && styles.punchButton,
      tone === 'secondary' && styles.secondaryButton, tone === 'reject' && styles.rejectButton, (pressed || disabled) && styles.dimmed]}>
    <Text style={[styles.buttonText, tone === 'secondary' && styles.secondaryText]}>{title}</Text>
  </Pressable>;
}

// The time of a punch in India, whatever the time zone of the phone.
function punchTime(at) {
  const time = new Date(new Date(at).getTime() + 330 * 60000);
  const month = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'][time.getUTCMonth()];
  const two = value => String(value).padStart(2, '0');
  return two(time.getUTCDate()) + ' ' + month + ', ' + two(time.getUTCHours()) + ':' + two(time.getUTCMinutes());
}

// Clock-ins and clock-outs whose time or location did not match.
function Approvals({ items, busy, onDecide, onRefresh }) {
  return <View style={styles.approvals}>
    <Text style={styles.subheading} accessibilityRole="header">Waiting for approval ({items.length})</Text>
    {items.length === 0 && <Text style={styles.muted}>Nothing is waiting for you.</Text>}
    {items.map(item => <View key={item.id} style={styles.approval}>
      <Text style={styles.approvalName}>{item.employee}</Text>
      <Text style={styles.muted}>{item.department}</Text>
      <Text style={styles.approvalText}>{item.checkIn ? 'Clock-in' : 'Clock-out'} at {punchTime(item.at)}</Text>
      <Text style={styles.approvalText}>{item.reason}</Text>
      {item.canDecide ? <View style={styles.decisions}>
        <View style={styles.decision}><Button title="Approve" disabled={busy} onPress={() => onDecide(item, 'Approved')} /></View>
        <View style={styles.decision}><Button title="Reject" tone="reject" disabled={busy} onPress={() => onDecide(item, 'Rejected')} /></View>
      </View> : <Text style={styles.muted}>Somebody else must review your own attendance.</Text>}
    </View>)}
    <Button title="Refresh list" tone="secondary" disabled={busy} onPress={onRefresh} />
  </View>;
}

// The captured photo with a line that rises from the bottom to the top of the head.
function FaceScan({ photo, headTop }) {
  const window = useWindowDimensions();
  const progress = useRef(new Animated.Value(0)).current;
  useEffect(() => {
    const animation = Animated.loop(Animated.timing(progress,
      { toValue: 1, duration: scanTime, easing: Easing.linear, useNativeDriver: true }));
    animation.start();
    return () => animation.stop();
  }, [progress]);
  const height = photo.height * Math.max(window.width / photo.width, window.height / photo.height);
  const top = Math.max(0, (window.height - height) / 2 + (headTop ?? 0.1) * height);
  return <View style={StyleSheet.absoluteFill}>
    <Image source={{ uri: 'data:image/jpeg;base64,' + photo.base64 }} resizeMode="cover" style={[StyleSheet.absoluteFill, styles.mirrored]} />
    <Animated.View style={[styles.scanLine, { transform: [{ translateY: progress.interpolate({ inputRange: [0, 1], outputRange: [window.height, top] }) }] }]}>
      <View style={styles.scanTrail} />
    </Animated.View>
  </View>;
}

export default function App() {
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [token, setToken] = useState('');
  const [message, setMessage] = useState('');
  const [busy, setBusy] = useState(false);
  const [registered, setRegistered] = useState(false);
  // An HR account does not have to be an employee; then it only approves.
  const [employee, setEmployee] = useState(true);
  // null when this account may not approve attendance.
  const [approvals, setApprovals] = useState(null);
  const [retryUntil, setRetryUntil] = useState(0);
  const [retrySeconds, setRetrySeconds] = useState(0);
  const [step, setStep] = useState(0);
  const [cameraVisible, setCameraVisible] = useState(false);
  const [cameraPrompt, setCameraPrompt] = useState('');
  const [cameraResult, setCameraResult] = useState(null);
  const [scan, setScan] = useState(null);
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
      setApprovals(null);
      throw new Error('Sign in with your employee email and password.');
    }
    const data = await response.json().catch(() => ({}));
    if (response.status === 429 && data.retryAfterSeconds > 0) startCooldown(data.retryAfterSeconds);
    if (!response.ok) throw Object.assign(new Error(data.message || data.detail || data.title || 'Attendance server unavailable.'), { status: response.status });
    return data;
  }

  // 403: not an approver. 404: the server is older than this app.
  async function loadApprovals(session) {
    try { return await post('attendance/approvals', undefined, session); }
    catch (error) {
      if (error.status === 403 || error.status === 404) return null;
      throw error;
    }
  }

  function decide(item, decision) {
    const verb = decision === 'Approved' ? 'Approve' : 'Reject';
    const action = item.checkIn ? 'clock-in' : 'clock-out';
    Alert.alert(verb + ' ' + action + '?', item.employee + ', ' + punchTime(item.at) + '. ' + (decision === 'Approved'
      ? 'It will count as attendance.' : 'It will not count as attendance.'), [
      { text: 'Cancel', style: 'cancel' },
      { text: verb, style: decision === 'Approved' ? 'default' : 'destructive', onPress: () => run(async () => {
        try { await post('attendance/approvals/' + item.id, { decision }); }
        catch (error) {
          // Somebody else may have decided it meanwhile, so the list is loaded again before the reason is shown.
          if (error.status === 400) setApprovals(await loadApprovals());
          throw error;
        }
        setApprovals(items => items?.filter(other => other.id !== item.id) ?? null);
        setMessage((decision === 'Approved' ? 'Approved: ' : 'Rejected: ') + action + ' of ' + item.employee + '.');
      }) }
    ]);
  }

  async function login() {
    const data = await post('auth/login', { email: email.trim(), password });
    if (!data.accessToken) throw new Error('The server did not return a session.');
    setPassword('');
    // A problem with the approvals must not keep anybody from clocking in.
    const waiting = await loadApprovals(data.accessToken).catch(() => null);
    let profile = null;
    try { profile = await post('attendance/me', undefined, data.accessToken); }
    catch (error) { if (!waiting || error.status !== 400) throw error; }
    startCooldown(profile?.retryAfterSeconds || 0);
    setEmployee(!!profile);
    setRegistered(!!profile?.faceRequired);
    setApprovals(waiting);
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
    if (!(await Location.requestForegroundPermissionsAsync()).granted) throw new Error('Location access is required for a punch.');
    // Wakes the GPS up, so that the position is ready when the scan needs it. Errors are reported there.
    locate().catch(() => {});
    if (!(await Camera.requestCameraPermissionsAsync()).granted) throw new Error('Camera access is required for a punch.');
    const session = { cancelled: false, ready: null, submitting: false };
    const cameraReady = new Promise(resolve => { session.ready = resolve; });
    cameraSession.current = session;
    setCameraPrompt('Look straight at the camera.');
    setCameraResult(null);
    setScan(null);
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
          if (!result.ready) { setCameraPrompt(result.message); continue; }
          session.submitting = true;
          const started = Date.now();
          setCameraPrompt('Scanning. Please wait a moment.');
          setScan({ photo, headTop: result.headTop });
          // The server accepts the photo no sooner than two seconds after the face check.
          const [coords] = await Promise.all([locate(), delay(2200)]);
          const day = await post('attendance/me/punches', { requestId, checkIn, latitude:coords.latitude, longitude:coords.longitude,
            faceImage:photo.base64, captureTicket:result.ticket });
          pending.current = null;
          await delay(scanTime - (Date.now() - started));
          const saved = day.punches.find(item => item.requestId === requestId);
          const waiting = saved?.approval === 'Pending';
          const text = waiting ? 'Sent to HR for approval. ' + saved.approvalReason
            : checkIn ? 'Approved. You are clocked in.' : 'Approved. You are clocked out.';
          setCameraResult(waiting ? 'pending' : 'approved');
          setCameraPrompt(text);
          setMessage(text);
          await delay(waiting ? 3500 : 2300);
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
      await delay(2300);
      throw error;
    } finally {
      if (pending.current) pending.current.ticket = null;
      cameraSession.current = null;
      setScan(null);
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
      {employee && (registered ? <>
      <Button tone="punch" disabled={busy || retrySeconds > 0} title="Clock in" onPress={() => run(() => punch(true))} />
      <Button tone="secondary" disabled={busy || retrySeconds > 0} title="Clock out" onPress={() => run(() => punch(false))} />
      {retrySeconds > 0 && <Text accessibilityLiveRegion="polite">Try again in {Math.floor(retrySeconds / 60)}:{String(retrySeconds % 60).padStart(2, '0')}</Text>}
      </> : <>
        <Text>Register your face for attendance. Step {step + 1} of 5. {poses[step]}.</Text>
        <Button disabled={busy} title={step === 0 ? 'I consent to face enrollment. Open camera' : 'Capture pose'} onPress={() => run(enroll)} />
      </>)}
      {approvals && <Approvals items={approvals} busy={busy} onDecide={decide} onRefresh={() => run(async () => setApprovals(await loadApprovals()))} />}
      <Button tone="secondary" disabled={busy} title="Sign out" onPress={() => { setToken(''); setApprovals(null); pending.current = null; setMessage(''); startCooldown(0); }} />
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
        {!cameraResult && !scan && <View pointerEvents="none" style={styles.faceGuide} />}
        {!cameraResult && scan && <FaceScan {...scan} />}
        {cameraResult && <View style={styles.resultArea}><View style={[styles.resultCircle, cameraResult === 'failed' && styles.failedCircle, cameraResult === 'pending' && styles.pendingCircle]}><Text style={[styles.resultSymbol, cameraResult === 'pending' && styles.pendingSymbol]}>{{ approved: '✓', pending: '…', failed: '×' }[cameraResult]}</Text></View></View>}
        <View style={styles.cameraFooter}><Text style={styles.cameraPrompt} accessibilityLiveRegion="polite">{cameraPrompt}</Text>
          {!cameraResult && !scan && <Button title="Cancel" tone="secondary" onPress={cancelPunch} />}</View>
      </View>
    </Modal>
  </SafeAreaView>;
}

const styles = StyleSheet.create({
  page: { flex: 1, backgroundColor: '#f3f4f8' },
  form: { margin: 16, padding: 20, gap: 16, backgroundColor: '#fff', borderRadius: 0, borderWidth: 1, borderColor: '#e3e5ef', elevation: 2 },
  heading: { fontSize: 24, fontWeight: '700', color: '#0c1c66' },
  input: { borderRadius: 0, borderWidth: 1, borderColor: '#e3e5ef', color: '#20212b', padding: 12, minHeight: 48 },
  button: { backgroundColor: '#0c1c66', borderRadius: 0, minHeight: 48, alignItems: 'center', justifyContent: 'center', padding: 12 },
  punchButton: { backgroundColor: '#0c1c66' },
  secondaryButton: { backgroundColor: '#f3f4f8', borderWidth: 1, borderColor: '#e3e5ef' },
  buttonText: { color: '#fff', fontSize: 16, fontWeight: '700', textAlign: 'center' },
  secondaryText: { color: '#0c1c66' },
  rejectButton: { backgroundColor: '#d71920' },
  approvals: { gap: 12, borderTopWidth: 1, borderColor: '#e3e5ef', paddingTop: 16 },
  subheading: { fontSize: 18, fontWeight: '700', color: '#0c1c66' },
  approval: { gap: 4, padding: 14, borderWidth: 1, borderColor: '#e3e5ef', backgroundColor: '#f3f4f8' },
  approvalName: { fontSize: 16, fontWeight: '700', color: '#0c1c66' },
  approvalText: { color: '#20212b' },
  muted: { color: '#63708a' },
  decisions: { flexDirection: 'row', gap: 10, marginTop: 8 },
  decision: { flex: 1 },
  dimmed: { opacity: 0.55 },
  cameraPage: { flex: 1, backgroundColor: '#090b0e', alignItems: 'center', justifyContent: 'center' },
  faceGuide: { width: '76%', height: '54%', borderWidth: 3, borderStyle: 'dashed', borderColor: '#ccd3f0', borderRadius: 240 },
  cameraFooter: { position: 'absolute', left: 0, right: 0, bottom: 0, padding: 24, gap: 12, backgroundColor: '#090b0ed9' },
  cameraPrompt: { color: '#fff', fontSize: 18, fontWeight: '600', textAlign: 'center' },
  resultArea: { flex: 1, justifyContent: 'center', alignItems: 'center' },
  resultCircle: { width: 110, height: 110, borderRadius: 55, backgroundColor: '#15803d', alignItems: 'center', justifyContent: 'center' },
  failedCircle: { backgroundColor: '#c94040' },
  pendingCircle: { backgroundColor: '#ccd3f0' },
  pendingSymbol: { color: '#0c1c66' },
  mirrored: { transform: [{ scaleX: -1 }] },
  scanLine: { position: 'absolute', left: 0, right: 0, top: 0, height: 3, backgroundColor: '#fff' },
  scanTrail: { position: 'absolute', left: 0, right: 0, top: 3, height: 70, backgroundColor: '#8ea2ff40' },
  resultSymbol: { color: '#fff', fontSize: 65, fontWeight: '700' }
});
