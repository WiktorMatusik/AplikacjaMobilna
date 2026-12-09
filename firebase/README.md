# Fall alerts without Cloud Functions

Fall alerts use an Android foreground sensor service and Firebase Authentication + Realtime Database. The caregiver app listens for new alert records and displays a local Android notification. This approach does not use Cloud Functions, an Admin SDK key, or FCM push sending.

## Firebase setup

1. In Firebase Console, register an Android app with package name `com.Projekt.CareLink`.
2. Download its `google-services.json` and place it beside `AplikacjaMobilna.csproj` in the repository root. Do not add a Firebase Admin SDK service-account key to the app.
3. Enable Email/Password under Authentication and create a Realtime Database. Use the same Firebase project for both.
4. Review `database.rules.json` before applying it. If the project already has rules, merge the rules carefully; replacing them can disable other database features. The included rules deny access to unspecified paths.
5. Deploy only the database rules. From the `firebase` directory, select your project and deploy:

   ```powershell
   firebase login
   firebase use --add
   firebase deploy --only database
   ```

No Node.js Functions dependencies, Cloud Functions deployment, FCM setup, billing plan, or service-account JSON are needed for this alert flow. Senior login lookup uses a private, hashed Realtime Database index; each senior writes only their own index entry, and caregivers can read a single matching entry rather than the user directory.

## Test the flow

- The Android app requires Android 5.0 (API 21) or later.
- Register or sign in with Firebase-backed accounts for a Senior and an Opiekun. The senior must have signed in after this version was installed so their login index is created.
- From the caregiver panel, request a link to the senior; the senior must accept it. Keep the caregiver app open on that panel to listen for new alerts.
- On the senior phone, grant notifications and (on Android 10+) activity-recognition permission, and confirm the ongoing fall-monitoring notification is visible.
- When the sensor detects a possible fall, the senior gets a 30-second cancel countdown. If not cancelled, the alert is written to Realtime Database and the caregiver panel displays a local notification when it receives the record.

## Important limitations

This is a best-effort safety aid, not a medical device or a guarantee that every fall will be detected. Sensor thresholds can miss falls or trigger false alarms; do not test by throwing or dropping a phone. The caregiver listener works only while its app process and database connection remain active; Android may suspend or terminate it in the background, and no alert is guaranteed when the app is closed or force-stopped. This design deliberately does not provide background push notifications. Continuous senior-side sensor monitoring uses battery; reboot recovery and iOS background monitoring are not provided.
