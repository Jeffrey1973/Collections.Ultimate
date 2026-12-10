import { Link } from 'react-router-dom'
import LegalLayout from './LegalLayout'
import { APP_NAME } from './site'

export default function TermsPage() {
  return (
    <LegalLayout title="Terms of use">
      <p>
        These terms apply when you use {APP_NAME}. By creating an account or using the app, you agree to them.
      </p>

      <h2>Your account</h2>
      <p>
        Keep your sign-in secure. You are responsible for what happens in your account and in households you
        own, including who you invite and what role you give them.
      </p>

      <h2>Your content</h2>
      <p>
        The books, notes and photos you add stay yours. You give us permission to store them and show them to
        you and the members of your household, only so the app can work. Upload only photos you took or have
        the right to use.
      </p>

      <h2>Acceptable use</h2>
      <p>
        Do not use {APP_NAME} to break the law, to access other people's households or accounts without
        permission, to overload or attack the service, or to copy book data from it in bulk. Downloading your own library is always fine.
      </p>

      <h2>Book information</h2>
      <p>
        Book details and covers often come from public catalogs. They can be incomplete or wrong, so check
        anything that matters, such as values for insurance.
      </p>

      <h2>Availability</h2>
      <p>
        We work to keep {APP_NAME} running and your data safe, but the service is provided as is, without
        guarantees that it will always be available or error-free. To the extent the law allows, we are not
        liable for losses that come from using or being unable to use it.
      </p>

      <h2>Ending your use</h2>
      <p>
        You can stop using {APP_NAME} and delete your account at any time from the{' '}
        <Link to="/account">Account page</Link>. We may suspend an account that breaks these terms.
      </p>

      <h2>Changes</h2>
      <p>
        If we change these terms, we will update the date at the top of this page. Using the app after a
        change means you accept the new terms.
      </p>

      <h2>Contact</h2>
      <p>See our <Link to="/support">support page</Link>.</p>
    </LegalLayout>
  )
}
