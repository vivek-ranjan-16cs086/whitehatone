import React, { useRef, useState } from 'react';
import { Button, SafeAreaView, ScrollView, StyleSheet, Text, TextInput } from 'react-native';
import * as ImagePicker from 'expo-image-picker';
import * as Location from 'expo-location';
import * as Crypto from 'expo-crypto';
import { File } from 'expo-file-system';

const origin = process.env.EXPO_PUBLIC_API_ORIGIN?.replace(/\/$/, '');

export default function App() {
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [token, setToken] = useState('');
  const [message, setMessage] = useState('');
  const [busy, setBusy] = useState(false);
  const pending = useRef(null);
  const lock = useRef(false);

  async function run(action) {
    if (lock.current) return;
    lock.current = true;
    setBusy(true);
    setMessage('');
    try { await action(); }
    catch (error) { setMessage(error.message); }
    finally { lock.current = false; setBusy(false); }
  }

  async function post(path, body) {
    if (!origin?.startsWith('https://')) throw new Error('Configure the HTTPS attendance server.');
    const headers = { 'Content-Type': 'application/json' };
    if (token) headers.Authorization = 'Bearer ' + token;
    const response = await fetch(origin + '/api/v1/' + path, {
      method: 'POST', headers, body: JSON.stringify(body)
    });
    if (response.status === 401) {
      pending.current = null;
      setToken('');
      throw new Error('Sign in with your employee email and password.');
    }
    const data = await response.json().catch(() => ({}));
    if (!response.ok) throw new Error(data.detail || data.title || 'Attendance server unavailable.');
    return data;
  }

  async function login() {
    const data = await post('auth/login', { email: email.trim(), password });
    if (!data.accessToken) throw new Error('The server did not return a session.');
    setPassword('');
    setToken(data.accessToken);
  }

  async function punch(checkIn) {
    if (!(await Location.requestForegroundPermissionsAsync()).granted ||
        !(await ImagePicker.requestCameraPermissionsAsync()).granted)
      throw new Error('Camera and location access are required for a punch.');
    const capture = await ImagePicker.launchCameraAsync({
      cameraType: ImagePicker.CameraType.front, mediaTypes: ['images'], base64: true, quality: 0.55
    });
    if (capture.canceled) return;
    const photo = capture.assets[0];
    try {
      if (!photo.base64 || photo.base64.length > 2796204)
        throw new Error('Photo exceeds the 2 MB limit. Retake the photo.');
      const { coords } = await Location.getCurrentPositionAsync({ accuracy: Location.Accuracy.High });
      if (pending.current?.checkIn !== checkIn)
        pending.current = { checkIn, requestId: Crypto.randomUUID() };
      await post('attendance/me/punches', {
        ...pending.current, latitude: coords.latitude, longitude: coords.longitude, faceImage: photo.base64
      });
      pending.current = null;
      setMessage(checkIn ? 'Checked in.' : 'Checked out.');
    } finally {
      const file = new File(photo.uri);
      if (file.exists) file.delete();
    }
  }

  return <SafeAreaView style={styles.page}><ScrollView contentContainerStyle={styles.form} keyboardShouldPersistTaps="handled">
    <Text style={styles.heading}>WhitehatOne attendance</Text>
    {token ? <>
      <Button disabled={busy} title="Check in" onPress={() => run(() => punch(true))} />
      <Button disabled={busy} title="Check out" onPress={() => run(() => punch(false))} />
      <Button disabled={busy} title="Sign out" onPress={() => { setToken(''); pending.current = null; setMessage(''); }} />
    </> : <>
      <TextInput style={styles.input} accessibilityLabel="Employee email" placeholder="Employee email" autoCapitalize="none" keyboardType="email-address" value={email} onChangeText={setEmail} />
      <TextInput style={styles.input} accessibilityLabel="Password" placeholder="Password" secureTextEntry value={password} onChangeText={setPassword} />
      <Button disabled={busy} title="Sign in" onPress={() => run(login)} />
    </>}
    <Text accessibilityLiveRegion="polite">{busy ? 'Working…' : message}</Text>
  </ScrollView></SafeAreaView>;
}

const styles = StyleSheet.create({
  page: { flex: 1, backgroundColor: '#fff' },
  form: { padding: 24, gap: 18 },
  heading: { fontSize: 26, fontWeight: '700' },
  input: { borderRadius: 6, borderWidth: 1, padding: 12 }
});
