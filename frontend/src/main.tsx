import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { RouterProvider } from 'react-router-dom'
import { createRouter } from '@/app/router'
import '@/styles/theme.css'
import '@/styles/polish.css'
import '@/styles/type.css'
import '@/styles/mobile.css'

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <RouterProvider router={createRouter()} />
  </StrictMode>,
)
