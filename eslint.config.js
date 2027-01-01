import js from '@eslint/js'
import globals from 'globals'
import reactHooks from 'eslint-plugin-react-hooks'
import reactRefresh from 'eslint-plugin-react-refresh'
import tseslint from 'typescript-eslint'
import { globalIgnores } from 'eslint/config'

export default tseslint.config([
  globalIgnores(['dist', 'e2e/test-results', 'e2e/playwright-report']),
  {
    files: ['**/*.{ts,tsx}'],
    extends: [
      js.configs.recommended,
      tseslint.configs.recommended,
      reactHooks.configs.flat['recommended-latest'],
      reactRefresh.configs.vite,
    ],
    languageOptions: {
      ecmaVersion: 2020,
      globals: globals.browser,
    },
  },
  {
    // What the app needs from a server goes through src/backend, so that it can be replaced
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/backend/**', 'src/__tests__/backend/**'],
    rules: {
      'no-restricted-imports': ['error', { patterns: ['@supabase/*', '**/backend/*'] }],
    },
  },
])
