import type { ReactNode } from 'react'
import './globals.css'

/** Tenant-free shell. The tenant's theme is added one level down, where the host is known. */
export default function RootLayout({ children }: { children: ReactNode }) {
  return (
    <html lang="en">
      <body>{children}</body>
    </html>
  )
}
