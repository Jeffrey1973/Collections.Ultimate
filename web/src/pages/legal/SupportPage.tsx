import { Link } from 'react-router-dom'
import LegalLayout from './LegalLayout'
import { APP_NAME, SUPPORT_EMAIL } from './site'

export default function SupportPage() {
  return (
    <LegalLayout title="Support" showUpdated={false}>
      <h2>Contact us</h2>
      {SUPPORT_EMAIL ? (
        <p>
          Email <a href={`mailto:${SUPPORT_EMAIL}`}>{SUPPORT_EMAIL}</a> with any question or problem. Include the
          email address you sign in with and, if something went wrong, what you were doing at the time.
        </p>
      ) : (
        <p>Our support email address is being set up. Please check back soon.</p>
      )}

      <h2>Common questions</h2>

      <h3>How do I add a book?</h3>
      <p>Choose Add Book, then scan the barcode with your camera or type the ISBN or title. {APP_NAME} fills in the details it can find.</p>

      <h3>How do I share my library with my family?</h3>
      <p>Each family member signs in to {APP_NAME} once to create their account. Then the household owner opens the menu with their name, chooses Households, adds each member by the email they sign in with, and chooses whether they can edit or only view.</p>

      <h3>Why are some book details or covers missing?</h3>
      <p>Details come from public catalogs, and not every book is listed. You can edit any book and upload your own cover photo.</p>

      <h3>How do I delete my account?</h3>
      <p>
        Open the menu with your name, choose Account, then Delete my account. Our{' '}
        <Link to="/privacy">privacy policy</Link> explains what is deleted.
      </p>

      <h3>Can I get a copy of my data?</h3>
      <p>
        Yes. Open the menu with your name, choose Account, then Download my library. You get a spreadsheet
        file (CSV) with every book in your household, which opens in Excel, Numbers or Google Sheets.
      </p>
    </LegalLayout>
  )
}
