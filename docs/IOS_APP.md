# iPhone app

The iPhone app is the same React app as the website, packaged with
[Capacitor](https://capacitorjs.com). The Xcode project lives in `web/ios`.
The app talks to the same server as the website, so deploy the server first.

## What you need

- A Mac with a current Xcode from the Mac App Store
- Node.js 24 or newer (the Capacitor 9 command-line tool won't run on older versions)
- An Apple Developer account (needed to put the app on your own phone for more
  than a week, and for the App Store)

## One-time setup

### 1. Server

`docker-compose.prod.yml` already allows the app's address (`capacitor://localhost`)
to call the API. Redeploy the server so it picks this up.

### 2. Auth0

In the Auth0 dashboard, open **Applications → your app → Settings** and add these,
keeping the website's entries. Replace `YOUR_AUTH0_DOMAIN` with your Auth0 domain
(for example `example.us.auth0.com`):

| Setting | Add |
|---|---|
| Allowed Callback URLs | `com.collectionsultimate.app://YOUR_AUTH0_DOMAIN/capacitor/com.collectionsultimate.app/callback` |
| Allowed Logout URLs | the same address as above |
| Allowed Origins (CORS) | `capacitor://localhost` |

Then turn on refresh tokens, which keep people signed in to the app:

- Same page, **Refresh Token Rotation**: turn on **Allow Refresh Token Rotation**.
- **Applications → APIs → your API → Settings**: turn on **Allow Offline Access**.

### 3. App settings file

```bash
cd web
cp .env.ios.example .env.ios
```

Fill in `.env.ios` with the same values the website uses, written as full `https://`
addresses. The build stops with a message if anything is missing.

## Build and run on your phone

```bash
cd web
npm install
npm run build:ios   # builds the app and copies it into the Xcode project
npm run ios         # opens Xcode
```

In Xcode:

1. Select the **App** project, then the **App** target, then **Signing & Capabilities**.
2. Choose your team under **Team**.
3. Plug in your iPhone, pick it at the top of the window, and press Run.

Run `npm run build:ios` again after each change to the web code.

## Before the App Store

- **Bundle ID.** The app is `com.collectionsultimate.app`. It can't change once the app
  is on the App Store. To use a different one, change it in `web/capacitor.config.json`,
  in Xcode (**Signing & Capabilities → Bundle Identifier**), and in the two Auth0
  addresses above.
- **Sign in with Apple.** Apple asks apps that offer Google sign-in to also offer Sign in
  with Apple. Auth0 has an Apple connection under **Authentication → Social**.
- **Version numbers.** Set **Version** and **Build** in Xcode under **General**. Each
  upload to App Store Connect needs a higher build number.
- **Icon and launch screen** are in `web/ios/App/App/Assets.xcassets`. They're drawn
  from `web/public/icon.svg`.
