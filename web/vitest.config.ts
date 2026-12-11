import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'

// Unit tests, including the speed checks for big libraries (see src/**/*.test.ts[x]).
export default defineConfig({
  plugins: [react()],
  test: {
    environment: 'jsdom',
    include: ['src/**/*.test.{ts,tsx}'],
  },
})
