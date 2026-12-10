import { Link } from 'react-router-dom'
import LegalLayout from './LegalLayout'
import { APP_NAME, SUPPORT_EMAIL } from './site'

export default function PrivacyPage() {
  return (
    <LegalLayout title="Privacy policy">
      <p>
        {APP_NAME} helps you catalog the books you own and share that catalog with the people in your
        household. This page explains what information the app keeps, why, who can see it, and how to delete it.
      </p>

      <h2>What we keep</h2>
      <ul>
        <li><strong>Your account:</strong> your name and email address from the sign-in you choose, and the first, last and display name you enter.</li>
        <li><strong>Your library:</strong> the books you add and everything you record about them, such as titles, editions, notes, condition, price paid, dates, reading status, ratings, shelf locations, categories, tags and cover photos you upload.</li>
        <li><strong>Book history:</strong> a log of changes to each book (for example added, moved or edited), including which household member made the change.</li>
        <li><strong>Households and libraries:</strong> which households and libraries you belong to and your role in each.</li>
        <li><strong>Settings:</strong> display and filter preferences you choose in the app.</li>
        <li><strong>Server logs:</strong> our servers record technical details of requests, such as IP address, browser type and time, to keep the service secure and fix problems.</li>
      </ul>

      <h2>The camera</h2>
      <p>
        When you scan a barcode, the camera image is read on your device to find the ISBN. Camera images are
        not sent to us. A photo leaves your device only when you choose to upload it as a book cover.
      </p>

      <h2>How we use it</h2>
      <p>
        We use your information only to run {APP_NAME}: to sign you in, store and show your library, share it
        with your household, and keep the service working and secure. We do not sell your information, show
        ads, or use advertising or analytics trackers.
      </p>

      <h2>Who can see it</h2>
      <ul>
        <li><strong>Your household:</strong> members of a household can see the books in it. What they can change depends on the role the household owner gives them.</li>
        <li><strong>Sign-in:</strong> sign-in is handled by Auth0 (Okta), which receives your email address and the details from the sign-in method you pick.</li>
        <li><strong>Hosting:</strong> your library and cover photos are stored on servers we rent from a hosting provider, which does not use them for its own purposes.</li>
        <li>
          <strong>Book lookups and covers:</strong> when you look up a book, the app sends the ISBN or title to
          public book catalogs such as Open Library, Google Books and the Library of Congress to fill in its
          details. When you browse your library, your device may load cover pictures straight from Google Books
          or Open Library, which tells them the ISBN of that book. Your name and email are not sent, but those
          services can see the IP address the request comes from.
        </li>
        <li><strong>The law:</strong> we may disclose information if the law requires it.</li>
      </ul>

      <h2>Storage on your device</h2>
      <p>
        The app keeps your sign-in session in your browser's local storage so you stay signed in. It does not
        use advertising cookies.
      </p>

      <h2>Keeping and deleting your information</h2>
      <p>
        We keep your information while your account exists. You can download a copy of your books as a
        spreadsheet file (CSV) from the <Link to="/account">Account page</Link> at any time. You can delete your account at any time from
        the <Link to="/account">Account page</Link> (open the menu with your name, then Account). Deleting it
        removes your account and every household where you are the only member, with all its books, and
        deletes the cover photos uploaded to those books. In a household you share with others, the books stay
        with that household, and you are removed from it.
      </p>
      <p>
        We also try to remove your sign-in with Auth0 at the same time. If that can't be done straight away,
        the Account page tells you, and you can ask us through the support page to finish it. The same goes
        for any cover photo that could not be deleted at once.
      </p>
      <p>
        Backups made before you deleted your account are not changed. They are deleted as they expire:
        copies on our own server within about 15 days, and encrypted off-site copies within 5 years.
      </p>

      <h2>Children</h2>
      <p>{APP_NAME} is not directed at children under 13, and we do not knowingly collect information from them.</p>

      <h2>Changes</h2>
      <p>If we change this policy, we will update the date at the top of this page.</p>

      <h2>Contact</h2>
      <p>
        Questions about your information go to our <Link to="/support">support page</Link>
        {SUPPORT_EMAIL && <> or <a href={`mailto:${SUPPORT_EMAIL}`}>{SUPPORT_EMAIL}</a></>}.
      </p>
    </LegalLayout>
  )
}
