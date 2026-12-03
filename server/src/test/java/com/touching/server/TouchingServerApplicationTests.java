package com.touching.server;

import org.junit.jupiter.api.Test;
import org.springframework.boot.test.context.SpringBootTest;

@SpringBootTest(properties = "spring.datasource.url=jdbc:h2:mem:context")   // 시험은 메모리 DB (server/data 파일을 건드리지 않음)
class TouchingServerApplicationTests {

	@Test
	void contextLoads() {
	}

}
