import axios, { type CreateAxiosDefaults } from 'axios'
import { API_BASE_URL } from '@/config'
import { allowedApiRequest } from './apiOrigin'
import { accessTokenForRequest, invalidateToken } from '@/stores/auth'

async function scopedFetch(input: RequestInfo | URL, init?: RequestInit) {
  const request = input instanceof Request ? input : new Request(input, init)
  if (!allowedApiRequest(request.url)) throw new Error('请求地址不属于当前 API。')
  const token = await accessTokenForRequest()
  if (!token) throw new Error('请先登录。')
  const headers = new Headers(request.headers)
  headers.set('Authorization', 'Bearer ' + token)
  const response = await fetch(request, { headers, credentials: 'omit', redirect: 'error', cache: 'no-store' })
  if (response.status === 401) invalidateToken(token)
  return response
}

export function createAuthenticatedClient(options: Pick<CreateAxiosDefaults, 'timeout' | 'headers'> = {}) {
  return axios.create({
    ...options,
    baseURL: API_BASE_URL,
    adapter: 'fetch',
    env: { fetch: scopedFetch },
  })
}
